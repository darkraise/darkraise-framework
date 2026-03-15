namespace Darkraise.Git;

/// <summary>
/// Constants for Git operations.
/// </summary>
public static class GitConsts
{
    /// <summary>
    /// Git configuration section names.
    /// </summary>
    public static class Section
    {
        /// <summary>Core configuration section.</summary>
        public const string Core = "core";

        /// <summary>Remote configuration section.</summary>
        public const string Remote = "remote";

        /// <summary>Branch configuration section.</summary>
        public const string Branch = "branch";

        /// <summary>GitFlow configuration section.</summary>
        public const string GitFlow = "gitflow";

        /// <summary>User configuration section.</summary>
        public const string User = "user";

        /// <summary>Safe configuration section.</summary>
        public const string Safe = "safe";

        /// <summary>Submodule configuration section.</summary>
        public const string Submodule = "submodule";
    }

    /// <summary>
    /// Git configuration property names.
    /// </summary>
    public static class Property
    {
        /// <summary>Remote URL property.</summary>
        public const string Url = "url";

        /// <summary>Fetch refspec property.</summary>
        public const string Fetch = "fetch";

        /// <summary>Push refspec property.</summary>
        public const string Push = "push";

        /// <summary>Branch remote property.</summary>
        public const string RemoteRef = "remote";

        /// <summary>Branch merge property.</summary>
        public const string Merge = "merge";

        /// <summary>User name property.</summary>
        public const string Name = "name";

        /// <summary>User email property.</summary>
        public const string Email = "email";

        /// <summary>Repository format version.</summary>
        public const string RepositoryFormatVersion = "repositoryformatversion";

        /// <summary>File mode support.</summary>
        public const string FileMode = "filemode";

        /// <summary>Bare repository flag.</summary>
        public const string Bare = "bare";

        /// <summary>Log all ref updates.</summary>
        public const string LogAllRefUpdates = "logallrefupdates";

        /// <summary>Directory property (used with safe section).</summary>
        public const string Directory = "directory";
    }

    /// <summary>
    /// Default values.
    /// </summary>
    public static class Defaults
    {
        /// <summary>Default remote name.</summary>
        public const string DefaultRemote = "origin";

        /// <summary>Default branch name.</summary>
        public const string DefaultBranch = "main";

        /// <summary>Legacy default branch name.</summary>
        public const string LegacyDefaultBranch = "master";
    }

    /// <summary>
    /// Git file names.
    /// </summary>
    public static class Files
    {
        /// <summary>Git directory name.</summary>
        public const string GitDir = ".git";

        /// <summary>Config file name.</summary>
        public const string Config = "config";

        /// <summary>HEAD file name.</summary>
        public const string Head = "HEAD";

        /// <summary>Index file name.</summary>
        public const string Index = "index";

        /// <summary>Git ignore file name.</summary>
        public const string GitIgnore = ".gitignore";

        /// <summary>Git attributes file name.</summary>
        public const string GitAttributes = ".gitattributes";
    }
}
