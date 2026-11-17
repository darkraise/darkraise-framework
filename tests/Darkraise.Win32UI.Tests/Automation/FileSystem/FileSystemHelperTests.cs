using System.Text;
using Darkraise.Win32UI.Automation.FileSystem;

namespace Darkraise.Win32UI.Tests.Automation.FileSystem;

public class FileSystemHelperTests : IDisposable
{
    readonly string _testDir;

    public FileSystemHelperTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_fstest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_testDir, true);
        }
        catch { }
        GC.SuppressFinalize(this);
    }

    // -----------------------------------------------------------------------
    // LoadText / SaveText
    // -----------------------------------------------------------------------

    [Fact]
    public void SaveText_LoadText_RoundTrip()
    {
        var path = Path.Combine(_testDir, "text.txt");
        FileSystemHelper.SaveText(path, "Hello World");
        var result = FileSystemHelper.LoadText(path);
        Assert.Equal("Hello World", result);
    }

    [Fact]
    public void SaveText_LoadText_WithEncoding()
    {
        var path = Path.Combine(_testDir, "encoded.txt");
        FileSystemHelper.SaveText(path, "Ünïcödé", Encoding.UTF8);
        var result = FileSystemHelper.LoadText(path, Encoding.UTF8);
        Assert.Equal("Ünïcödé", result);
    }

    [Fact]
    public void SaveText_CreatesFileIfNotExists()
    {
        var path = Path.Combine(_testDir, "newfile.txt");
        Assert.False(File.Exists(path));
        FileSystemHelper.SaveText(path, "content");
        Assert.True(File.Exists(path));
    }

    // -----------------------------------------------------------------------
    // LoadBytes / SaveBytes
    // -----------------------------------------------------------------------

    [Fact]
    public void SaveBytes_LoadBytes_RoundTrip()
    {
        var path = Path.Combine(_testDir, "data.bin");
        byte[] data = [0x00, 0xFF, 0x42, 0xAB];
        FileSystemHelper.SaveBytes(path, data);
        var result = FileSystemHelper.LoadBytes(path);
        Assert.Equal(data, result);
    }

    [Fact]
    public void LoadBytes_EmptyFile()
    {
        var path = Path.Combine(_testDir, "empty.bin");
        File.WriteAllBytes(path, []);
        var result = FileSystemHelper.LoadBytes(path);
        Assert.Empty(result);
    }

    // -----------------------------------------------------------------------
    // Exists
    // -----------------------------------------------------------------------

    [Fact]
    public void Exists_File_ReturnsTrue()
    {
        var path = Path.Combine(_testDir, "exists.txt");
        File.WriteAllText(path, "test");
        Assert.True(FileSystemHelper.Exists(path));
    }

    [Fact]
    public void Exists_Directory_ReturnsTrue()
    {
        Assert.True(FileSystemHelper.Exists(_testDir));
    }

    [Fact]
    public void Exists_Missing_ReturnsFalse()
    {
        Assert.False(FileSystemHelper.Exists(Path.Combine(_testDir, "nonexistent")));
    }

    // -----------------------------------------------------------------------
    // GetSize
    // -----------------------------------------------------------------------

    [Fact]
    public void GetSize_ReturnsCorrectSize()
    {
        var path = Path.Combine(_testDir, "sized.txt");
        var data = new byte[1234];
        File.WriteAllBytes(path, data);
        Assert.Equal(1234, FileSystemHelper.GetSize(path));
    }

    [Fact]
    public void GetSize_EmptyFile_ReturnsZero()
    {
        var path = Path.Combine(_testDir, "empty.txt");
        File.WriteAllBytes(path, []);
        Assert.Equal(0, FileSystemHelper.GetSize(path));
    }

    // -----------------------------------------------------------------------
    // GetAttributes / SetAttributes
    // -----------------------------------------------------------------------

    [Fact]
    public void GetAttributes_ReturnsFileAttributes()
    {
        var path = Path.Combine(_testDir, "attrs.txt");
        File.WriteAllText(path, "test");
        var attrs = FileSystemHelper.GetAttributes(path);
        Assert.False(attrs.HasFlag(FileAttributes.Directory));
    }

    [Fact]
    public void SetAttributes_ReadOnly_RoundTrip()
    {
        var path = Path.Combine(_testDir, "readonly.txt");
        File.WriteAllText(path, "test");

        FileSystemHelper.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.True(FileSystemHelper.GetAttributes(path).HasFlag(FileAttributes.ReadOnly));

        // Clean up: remove read-only so test cleanup can delete
        FileSystemHelper.SetAttributes(path, FileAttributes.Normal);
    }

    // -----------------------------------------------------------------------
    // GetLastWriteTime
    // -----------------------------------------------------------------------

    [Fact]
    public void GetLastWriteTime_ReturnsRecentTime()
    {
        var path = Path.Combine(_testDir, "timed.txt");
        File.WriteAllText(path, "test");
        var writeTime = FileSystemHelper.GetLastWriteTime(path);
        var diff = DateTime.Now - writeTime;
        Assert.True(diff.TotalSeconds < 60);
    }

    // -----------------------------------------------------------------------
    // GetDirectories
    // -----------------------------------------------------------------------

    [Fact]
    public void GetDirectories_ReturnsSubdirectories()
    {
        Directory.CreateDirectory(Path.Combine(_testDir, "sub1"));
        Directory.CreateDirectory(Path.Combine(_testDir, "sub2"));
        var dirs = FileSystemHelper.GetDirectories(_testDir);
        Assert.Equal(2, dirs.Length);
    }

    [Fact]
    public void GetDirectories_Recursive()
    {
        Directory.CreateDirectory(Path.Combine(_testDir, "a", "b"));
        var dirs = FileSystemHelper.GetDirectories(_testDir, "*", recursive: true);
        Assert.True(dirs.Length >= 2); // "a" and "a/b"
    }

    [Fact]
    public void GetDirectories_WithPattern()
    {
        Directory.CreateDirectory(Path.Combine(_testDir, "src"));
        Directory.CreateDirectory(Path.Combine(_testDir, "test"));
        Directory.CreateDirectory(Path.Combine(_testDir, "docs"));
        var dirs = FileSystemHelper.GetDirectories(_testDir, "s*");
        Assert.Single(dirs);
        Assert.Contains("src", dirs[0]);
    }

    // -----------------------------------------------------------------------
    // EnsureDirectory
    // -----------------------------------------------------------------------

    [Fact]
    public void EnsureDirectory_CreatesDirectory()
    {
        var dir = Path.Combine(_testDir, "ensured");
        Assert.False(Directory.Exists(dir));
        FileSystemHelper.EnsureDirectory(dir);
        Assert.True(Directory.Exists(dir));
    }

    [Fact]
    public void EnsureDirectory_ExistingDirectory_NoError()
    {
        FileSystemHelper.EnsureDirectory(_testDir); // already exists
        Assert.True(Directory.Exists(_testDir));
    }

    [Fact]
    public void EnsureDirectory_ReturnsPath()
    {
        var dir = Path.Combine(_testDir, "returned");
        var result = FileSystemHelper.EnsureDirectory(dir);
        Assert.Equal(dir, result);
    }

    // -----------------------------------------------------------------------
    // FormatFileSize
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1.00 KB")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(1048576, "1.00 MB")]
    [InlineData(1073741824, "1.00 GB")]
    [InlineData(-1, "0 B")]
    public void FormatFileSize_VariousSizes(long bytes, string expected)
    {
        Assert.Equal(expected, FileSystemHelper.FormatFileSize(bytes));
    }

    // -----------------------------------------------------------------------
    // FindFiles
    // -----------------------------------------------------------------------

    [Fact]
    public void FindFiles_ReturnsMatchingFiles()
    {
        File.WriteAllText(Path.Combine(_testDir, "a.txt"), "");
        File.WriteAllText(Path.Combine(_testDir, "b.txt"), "");
        File.WriteAllText(Path.Combine(_testDir, "c.log"), "");

        var txtFiles = FileSystemHelper.FindFiles(_testDir, "*.txt", recursive: false);
        Assert.Equal(2, txtFiles.Length);
    }

    // -----------------------------------------------------------------------
    // GetUniqueFileName
    // -----------------------------------------------------------------------

    [Fact]
    public void GetUniqueFileName_NoConflict_ReturnsSame()
    {
        var path = Path.Combine(_testDir, "unique.txt");
        Assert.Equal(path, FileSystemHelper.GetUniqueFileName(path));
    }

    [Fact]
    public void GetUniqueFileName_WithConflict_AppendsSuffix()
    {
        var path = Path.Combine(_testDir, "existing.txt");
        File.WriteAllText(path, "");
        var result = FileSystemHelper.GetUniqueFileName(path);
        Assert.NotEqual(path, result);
        Assert.Contains("existing (1).txt", result);
    }

    // -----------------------------------------------------------------------
    // MoveToRecycleBin
    // -----------------------------------------------------------------------

    [Fact]
    public void MoveToRecycleBin_PutsTheFileInTheRecycleBin()
    {
        var path = Path.Combine(_testDir, "recycled-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
        File.WriteAllText(path, "recycle me");
        var root = Path.GetPathRoot(path)!;
        var before = RecycleBinItems(root);

        FileSystemHelper.MoveToRecycleBin(path);

        Assert.False(File.Exists(path));
        Assert.True(RecycleBinItems(root) > before, "The file was deleted, not recycled.");
    }

    static long RecycleBinItems(string root)
    {
        var info = new ShQueryRbInfo { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<ShQueryRbInfo>() };
        Assert.Equal(0, SHQueryRecycleBinW(root, ref info));
        return info.i64NumItems;
    }

    struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SHQueryRecycleBinW(string pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [Fact]
    public void MoveToRecycleBin_MissingFile_Throws()
    {
        var path = Path.Combine(_testDir, "missing.txt");
        Assert.Throws<FileNotFoundException>(() => FileSystemHelper.MoveToRecycleBin(path));
    }
}
