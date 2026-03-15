using System.Windows.Input;
using Darkraise.Text;
using Darkraise.Text.Ini;
using Darkraise.Text.Ini.Core;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class TextToolsDemoViewModel : DarkraiseScreen
{
    private string _iniInput = """
        ; Application configuration
        [General]
        AppName = Darkraise Demo
        Version = 1.0.0
        Debug = false

        [Database]
        Host = localhost
        Port = 5432
        Name = mydb
        Username = admin
        ; Password should be stored securely
        Password = secret123

        [Logging]
        Level = Information
        FilePath = logs/app.log
        MaxFileSize = 10485760
        """;

    private string _iniOutput = "";
    private string _encryptInput = "Hello, Darkraise!";
    private string _encryptKey = "my-secret-key";
    private string _encryptedText = "";
    private string _decryptedText = "";

    public TextToolsDemoViewModel()
    {
        DisplayName = "Text Tools";
    }

    public string IniInput
    {
        get => _iniInput;
        set => Set(ref _iniInput, value);
    }

    public string IniOutput
    {
        get => _iniOutput;
        set => Set(ref _iniOutput, value);
    }

    public string EncryptInput
    {
        get => _encryptInput;
        set => Set(ref _encryptInput, value);
    }

    public string EncryptKey
    {
        get => _encryptKey;
        set => Set(ref _encryptKey, value);
    }

    public string EncryptedText
    {
        get => _encryptedText;
        set => Set(ref _encryptedText, value);
    }

    public string DecryptedText
    {
        get => _decryptedText;
        set => Set(ref _decryptedText, value);
    }

    public ICommand ParseIniCommand => new RelayCommand(ParseIni);
    public ICommand SerializeIniCommand => new RelayCommand(SerializeIni);
    public ICommand ModifyIniCommand => new RelayCommand(ModifyIni);
    public ICommand EncryptCommand => new RelayCommand(Encrypt);
    public ICommand DecryptCommand => new RelayCommand(Decrypt);

    private void ParseIni()
    {
        try
        {
            var parser = new IniParser();
            var iniFile = parser.Parse(IniInput);
            var lines = new List<string> { "=== Parsed INI File ===" };

            if (iniFile.Properties.Any())
            {
                lines.Add("Global Properties:");
                foreach (var prop in iniFile.Properties)
                    lines.Add($"  {prop.Key} = {prop.Value}");
            }

            foreach (var section in iniFile.Sections)
            {
                lines.Add($"\n[{section.SectionName}]");
                foreach (var prop in section.Properties)
                    lines.Add($"  {prop.Key} = {prop.Value}");
            }

            IniOutput = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            IniOutput = $"Parse error: {ex.Message}";
        }
    }

    private void SerializeIni()
    {
        try
        {
            var parser = new IniParser();
            var iniFile = parser.Parse(IniInput);
            var serializer = new IniFileSerializer();
            IniOutput = "=== Serialized INI ===\n\n" + serializer.Serialize(iniFile);
        }
        catch (Exception ex)
        {
            IniOutput = $"Serialize error: {ex.Message}";
        }
    }

    private void ModifyIni()
    {
        try
        {
            var parser = new IniParser();
            var iniFile = parser.Parse(IniInput);

            // Modify existing value
            var dbSection = iniFile.Sections["Database"];
            if (dbSection != null)
            {
                dbSection.Property("Port").Value = "3306";
                dbSection.Property("Name").Value = "updated_db";
            }

            // Add new section
            var newSection = new IniSection("Redis");
            newSection.Properties.Add(new IniProperty("Host", "127.0.0.1"));
            newSection.Properties.Add(new IniProperty("Port", "6379"));
            newSection.Properties.Add(new IniProperty("Database", "0"));
            iniFile.Sections.Add(newSection);

            var serializer = new IniFileSerializer();
            IniOutput = "=== Modified INI ===\n\n" + serializer.Serialize(iniFile);
        }
        catch (Exception ex)
        {
            IniOutput = $"Modify error: {ex.Message}";
        }
    }

    private void Encrypt()
    {
        try
        {
            if (string.IsNullOrEmpty(EncryptInput) || string.IsNullOrEmpty(EncryptKey))
            {
                EncryptedText = "Please provide both text and key.";
                return;
            }

            EncryptedText = TextEncryptor.Encrypt(EncryptInput, EncryptKey);
            DecryptedText = "";
        }
        catch (Exception ex)
        {
            EncryptedText = $"Encryption error: {ex.Message}";
        }
    }

    private void Decrypt()
    {
        try
        {
            if (string.IsNullOrEmpty(EncryptedText) || string.IsNullOrEmpty(EncryptKey))
            {
                DecryptedText = "Please encrypt something first.";
                return;
            }

            DecryptedText = TextEncryptor.Decrypt(EncryptedText, EncryptKey);
        }
        catch (Exception ex)
        {
            DecryptedText = $"Decryption error: {ex.Message}";
        }
    }
}
