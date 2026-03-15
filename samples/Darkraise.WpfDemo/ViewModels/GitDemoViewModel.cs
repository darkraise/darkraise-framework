using System.Windows.Input;
using Darkraise.Git;
using Darkraise.WpfEx;
using Microsoft.Win32;

namespace Darkraise.WpfDemo.ViewModels;

public class GitDemoViewModel : DarkraiseScreen
{
    private string _repoPath = "";
    private string _repoInfo = "";
    private string _statusOutput = "";
    private string _logOutput = "";
    private string _branchOutput = "";
    private string _scanPath = "";
    private string _scanResult = "";
    private string _safeDirectoryOutput = "";

    public GitDemoViewModel()
    {
        DisplayName = "Git";
    }

    public string RepoPath
    {
        get => _repoPath;
        set => Set(ref _repoPath, value);
    }

    public string RepoInfo
    {
        get => _repoInfo;
        set => Set(ref _repoInfo, value);
    }

    public string StatusOutput
    {
        get => _statusOutput;
        set => Set(ref _statusOutput, value);
    }

    public string LogOutput
    {
        get => _logOutput;
        set => Set(ref _logOutput, value);
    }

    public string BranchOutput
    {
        get => _branchOutput;
        set => Set(ref _branchOutput, value);
    }

    public string ScanPath
    {
        get => _scanPath;
        set => Set(ref _scanPath, value);
    }

    public string ScanResult
    {
        get => _scanResult;
        set => Set(ref _scanResult, value);
    }

    public string SafeDirectoryOutput
    {
        get => _safeDirectoryOutput;
        set => Set(ref _safeDirectoryOutput, value);
    }

    public ICommand BrowseRepoCommand => new RelayCommand(BrowseRepo);
    public ICommand OpenRepoCommand => new RelayCommand(OpenRepo);
    public ICommand GetStatusCommand => new RelayCommand(GetStatus);
    public ICommand GetLogCommand => new RelayCommand(GetLog);
    public ICommand GetBranchesCommand => new RelayCommand(GetBranches);
    public ICommand BrowseScanPathCommand => new RelayCommand(BrowseScanPath);
    public ICommand ScanReposCommand => new RelayCommand(ScanRepos);
    public ICommand MarkAsSafeCommand => new RelayCommand(MarkAsSafe);
    public ICommand ListSafeDirectoriesCommand => new RelayCommand(ListSafeDirectories);

    private void BrowseRepo()
    {
        var dialog = new OpenFolderDialog { Title = "Select Git Repository" };
        if (dialog.ShowDialog() == true)
        {
            RepoPath = dialog.FolderName;
            OpenRepo();
        }
    }

    private void OpenRepo()
    {
        if (string.IsNullOrWhiteSpace(RepoPath))
        {
            RepoInfo = "Please select a repository path.";
            return;
        }

        try
        {
            if (GitRepository.TryOpen(RepoPath, out var repo) && repo != null)
            {
                RepoInfo = $"Repository: {repo.Name}\n" +
                           $"Path: {repo.Path}\n" +
                           $"Branch: {repo.CurrentBranch ?? "(detached)"}\n" +
                           $"Head: {repo.Head?[..Math.Min(8, repo.Head.Length)] ?? "N/A"}";
                repo.Dispose();
            }
            else
            {
                RepoInfo = $"Not a valid Git repository: {RepoPath}";
            }
        }
        catch (Exception ex)
        {
            if (ex.Message.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase))
            {
                RepoInfo = $"Dubious ownership detected for: {RepoPath}\n" +
                           "Use 'Mark as Safe' below to add this directory to safe.directory.";
            }
            else
            {
                RepoInfo = $"Error opening repository: {ex.Message}";
            }
        }
    }

    private async void GetStatus()
    {
        if (string.IsNullOrWhiteSpace(RepoPath))
        {
            StatusOutput = "Open a repository first.";
            return;
        }

        try
        {
            using var repo = GitRepository.Open(RepoPath);
            var result = await repo.StatusAsync();
            StatusOutput = result.Success
                ? (string.IsNullOrWhiteSpace(result.OutputText) ? "Working tree clean" : result.OutputText)
                : $"Error: {result.ErrorText}";
        }
        catch (Exception ex)
        {
            StatusOutput = $"Error: {ex.Message}";
        }
    }

    private async void GetLog()
    {
        if (string.IsNullOrWhiteSpace(RepoPath))
        {
            LogOutput = "Open a repository first.";
            return;
        }

        try
        {
            using var repo = GitRepository.Open(RepoPath);
            var logs = await repo.GetLogAsync(count: 15);
            LogOutput = logs.Count > 0
                ? string.Join("\n", logs)
                : "No commits found.";
        }
        catch (Exception ex)
        {
            LogOutput = $"Error: {ex.Message}";
        }
    }

    private async void GetBranches()
    {
        if (string.IsNullOrWhiteSpace(RepoPath))
        {
            BranchOutput = "Open a repository first.";
            return;
        }

        try
        {
            using var repo = GitRepository.Open(RepoPath);
            var branches = await repo.GetBranchesAsync(includeRemote: true);
            BranchOutput = branches.Count > 0
                ? string.Join("\n", branches)
                : "No branches found.";
        }
        catch (Exception ex)
        {
            BranchOutput = $"Error: {ex.Message}";
        }
    }

    private void BrowseScanPath()
    {
        var dialog = new OpenFolderDialog { Title = "Select Directory to Scan" };
        if (dialog.ShowDialog() == true)
        {
            ScanPath = dialog.FolderName;
        }
    }

    private async void MarkAsSafe()
    {
        if (string.IsNullOrWhiteSpace(RepoPath))
        {
            SafeDirectoryOutput = "Please select a repository path first.";
            return;
        }

        try
        {
            using var command = new GitCommand(RepoPath, "safe-dir");
            var isSafe = await command.IsSafeDirectoryAsync(RepoPath);
            if (isSafe)
            {
                SafeDirectoryOutput = $"Already marked as safe: {RepoPath}";
                return;
            }

            var result = await command.AddSafeDirectoryAsync(RepoPath);
            SafeDirectoryOutput = result.Success
                ? $"Marked as safe: {RepoPath}"
                : $"Error: {result.ErrorText}";

            if (result.Success)
                OpenRepo();
        }
        catch (Exception ex)
        {
            SafeDirectoryOutput = $"Error: {ex.Message}";
        }
    }

    private async void ListSafeDirectories()
    {
        try
        {
            using var command = new GitCommand(".", "safe-dir");
            var directories = await command.GetSafeDirectoriesAsync();
            SafeDirectoryOutput = directories.Count > 0
                ? $"Safe directories ({directories.Count}):\n" + string.Join("\n", directories.Select(d => $"  {d}"))
                : "No safe directories configured.";
        }
        catch (Exception ex)
        {
            SafeDirectoryOutput = $"Error: {ex.Message}";
        }
    }

    private async void ScanRepos()
    {
        if (string.IsNullOrWhiteSpace(ScanPath))
        {
            ScanResult = "Please select a scan path.";
            return;
        }

        ScanResult = $"Scanning {ScanPath}...";
        try
        {
            var workDir = new GitWorkingDirectory(ScanPath);
            var repos = await workDir.ScanAsync(maxDepth: 3);
            if (repos.Count == 0)
            {
                ScanResult = "No Git repositories found.";
                return;
            }

            var lines = new List<string> { $"Found {repos.Count} repositories:", "" };
            foreach (var repo in repos)
            {
                lines.Add($"  {repo.Name} ({repo.CurrentBranch ?? "detached"})");
                lines.Add($"    {repo.Path}");
                repo.Dispose();
            }

            ScanResult = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            ScanResult = $"Scan error: {ex.Message}";
        }
    }
}
