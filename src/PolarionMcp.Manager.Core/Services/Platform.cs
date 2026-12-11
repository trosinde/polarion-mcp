namespace PolarionMcp.Manager.Core.Services;

/// <summary>"Start with Windows" (spec manager-app): a value under the current user's Run key.</summary>
public interface IAutostart
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}

/// <summary>What the view models need from the desktop: clipboard, Explorer, file dialog.</summary>
public interface IShell
{
    void CopyText(string text);

    void OpenFolder(string path);

    /// <summary>Asks where to save a CSV file; null when the user cancelled.</summary>
    string? AskSaveCsvPath(string suggestedName);

    /// <summary>Asks a yes/no question, such as before removing a connection.</summary>
    bool Confirm(string question);
}

/// <summary>For tests and for platforms without a desktop.</summary>
public sealed class MemoryAutostart : IAutostart
{
    public bool IsEnabled { get; private set; }

    public void SetEnabled(bool enabled) => IsEnabled = enabled;
}

/// <summary>Records what the view models asked the desktop to do; for tests.</summary>
public sealed class RecordingShell : IShell
{
    public List<string> Copied { get; } = [];

    public List<string> Opened { get; } = [];

    public string? SavePath { get; set; }

    public void CopyText(string text) => Copied.Add(text);

    public void OpenFolder(string path) => Opened.Add(path);

    public bool ConfirmAnswer { get; set; } = true;

    public List<string> Questions { get; } = [];

    public string? AskSaveCsvPath(string suggestedName) => SavePath;

    public bool Confirm(string question)
    {
        Questions.Add(question);
        return ConfirmAnswer;
    }
}
