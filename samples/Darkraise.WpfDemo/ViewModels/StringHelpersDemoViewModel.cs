using System.Text;
using System.Windows.Input;
using Darkraise.Extensions;
using Darkraise.Helpers;
using Darkraise.WpfEx;

namespace Darkraise.WpfDemo.ViewModels;

public class StringHelpersDemoViewModel : DarkraiseScreen
{
    private string _stringInput = "Hello, Darkraise World!";
    private string _stringResult = "";
    private string _urlInput = "https://www.example.com/path?key=value&name=test";
    private string _urlResult = "";
    private string _hexInput = "Hello";
    private string _hexResult = "";
    private string _randomResult = "";
    private string _sha256Input = "Darkraise";
    private string _sha256Result = "";

    public StringHelpersDemoViewModel()
    {
        DisplayName = "Strings";
    }

    public string StringInput
    {
        get => _stringInput;
        set => Set(ref _stringInput, value);
    }

    public string StringResult
    {
        get => _stringResult;
        set => Set(ref _stringResult, value);
    }

    public string UrlInput
    {
        get => _urlInput;
        set => Set(ref _urlInput, value);
    }

    public string UrlResult
    {
        get => _urlResult;
        set => Set(ref _urlResult, value);
    }

    public string HexInput
    {
        get => _hexInput;
        set => Set(ref _hexInput, value);
    }

    public string HexResult
    {
        get => _hexResult;
        set => Set(ref _hexResult, value);
    }

    public string RandomResult
    {
        get => _randomResult;
        set => Set(ref _randomResult, value);
    }

    public string Sha256Input
    {
        get => _sha256Input;
        set => Set(ref _sha256Input, value);
    }

    public string Sha256Result
    {
        get => _sha256Result;
        set => Set(ref _sha256Result, value);
    }

    public ICommand RunStringExtensionsCommand => new RelayCommand(RunStringExtensions);
    public ICommand RunUrlHelperCommand => new RelayCommand(RunUrlHelper);
    public ICommand HexEncodeCommand => new RelayCommand(HexEncode);
    public ICommand HexDecodeCommand => new RelayCommand(HexDecode);
    public ICommand GenerateRandomCommand => new RelayCommand(GenerateRandom);
    public ICommand GenerateUuidCommand => new RelayCommand(GenerateUuid);
    public ICommand ComputeSha256Command => new RelayCommand(ComputeSha256);

    private void RunStringExtensions()
    {
        if (string.IsNullOrEmpty(StringInput))
        {
            StringResult = "Please enter a string.";
            return;
        }

        var lines = new List<string>
        {
            $"Input: \"{StringInput}\"",
            "",
            "--- String Extensions ---",
            $"LeftOf(','): \"{StringInput.LeftOf(',')}\"",
            $"RightOf(','): \"{StringInput.RightOf(',')}\"",
            $"LastLeftOf(' '): \"{StringInput.LastLeftOf(' ')}\"",
            $"LastRightOf(' '): \"{StringInput.LastRightOf(' ')}\"",
            $"IsLower: {StringInput.IsLower()}",
            $"IsUpper: {StringInput.IsUpper()}",
            $"IsCapitalized: {StringInput.IsCapitalized()}",
            $"Capitalize: \"{StringInput.Capitalize()}\"",
            $"CapitalizeWords: \"{StringInput.CapitalizeWords()}\"",
            $"ContainsAny(\"Hello\",\"Bye\"): {StringInput.ContainsAny("Hello", "Bye")}",
            $"ContainsAny(\"Foo\",\"Bar\"): {StringInput.ContainsAny("Foo", "Bar")}",
        };

        if (StringInput.Contains(' '))
        {
            var (left, sep, right) = StringInput.Partition(" ");
            lines.Add($"Partition(' '): Left=\"{left}\", Sep=\"{sep}\", Right=\"{right}\"");
        }

        lines.Add($"NormalizeVn: \"{StringInput.NormalizeVn()}\"");
        lines.Add($"ToSha256: \"{StringInput.ToSha256()[..16]}...\"");

        StringResult = string.Join("\n", lines);
    }

    private void RunUrlHelper()
    {
        if (string.IsNullOrEmpty(UrlInput))
        {
            UrlResult = "Please enter a URL.";
            return;
        }

        var lines = new List<string>
        {
            $"Input: {UrlInput}",
            "",
            "--- URL Helper ---",
            $"GetHost: {UrlHelper.GetHost(UrlInput)}",
            $"GetHostWithoutWww: {UrlHelper.GetHostWithoutWww(UrlInput)}",
        };

        try
        {
            lines.Add($"ExtractHostFromUrl: {UrlInput.ExtractHostFromUrl()}");
        }
        catch (Exception ex)
        {
            lines.Add($"ExtractHostFromUrl: Error - {ex.Message}");
        }

        UrlResult = string.Join("\n", lines);
    }

    private void HexEncode()
    {
        if (string.IsNullOrEmpty(HexInput))
        {
            HexResult = "Please enter text to encode.";
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(HexInput);
        var hex = Convert.ToHexString(bytes);
        HexResult = $"Text: \"{HexInput}\"\nBytes: [{string.Join(", ", bytes)}]\nHex: {hex}\nLength: {bytes.Length} bytes";
    }

    private void HexDecode()
    {
        if (string.IsNullOrEmpty(HexResult) || !HexResult.Contains("Hex: "))
        {
            HexResult = "Encode something first.";
            return;
        }

        try
        {
            var hexLine = HexResult.Split('\n')
                .FirstOrDefault(l => l.StartsWith("Hex: "));
            if (hexLine == null) return;

            var hex = hexLine["Hex: ".Length..];
            var bytes = Convert.FromHexString(hex);
            var text = Encoding.UTF8.GetString(bytes);
            HexResult += $"\n\nDecoded: \"{text}\"";
        }
        catch (Exception ex)
        {
            HexResult += $"\nDecode error: {ex.Message}";
        }
    }

    private void GenerateRandom()
    {
        var lines = new List<string>
        {
            "--- Random Strings (StringHelper) ---",
            $"RandomString(8):  {StringHelper.RandomString(8)}",
            $"RandomString(16): {StringHelper.RandomString(16)}",
            $"RandomString(32): {StringHelper.RandomString(32)}",
            "",
            "--- Random Number Strings ---",
            $"RandomNumberString(6):  {StringHelper.RandomNumberString(6)}",
            $"RandomNumberString(10): {StringHelper.RandomNumberString(10)}",
        };

        RandomResult = string.Join("\n", lines);
    }

    private void GenerateUuid()
    {
        var uuid = Guid.NewGuid().ToString();
        var lines = new List<string>
        {
            "--- UUID ---",
            $"New UUID: {uuid}",
            $"IsUuid(\"{uuid}\"): {uuid.IsUuid()}",
            $"IsUuid(\"not-a-uuid\"): {"not-a-uuid".IsUuid()}",
            $"IsUuid(\"\"): {"".IsUuid()}",
        };

        RandomResult = string.Join("\n", lines);
    }

    private void ComputeSha256()
    {
        if (string.IsNullOrEmpty(Sha256Input))
        {
            Sha256Result = "Please enter text.";
            return;
        }

        Sha256Result = Sha256Input.ToSha256();
    }
}
