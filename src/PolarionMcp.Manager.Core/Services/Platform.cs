namespace PolarionMcp.Manager.Core.Services;

/// <summary>"Start with Windows" (spec manager-app): a value under the current user's Run key.</summary>
public interface IAutostart
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}

/// <summary>What the view models need from the desktop: clipboard, Explorer, file, folder and message dialogs.</summary>
public interface IShell
{
    void CopyText(string text);

    void OpenFolder(string path);

    /// <summary>Asks where to save a CSV file; null when the user cancelled.</summary>
    string? AskSaveCsvPath(string suggestedName);

    /// <summary>Asks a yes/no question, such as before removing a connection.</summary>
    bool Confirm(string question);

    /// <summary>Shows a message, such as "Added" after writing a client file.</summary>
    void ShowInfo(string title, string message);

    /// <summary>Shows an error, such as "Not added" when a client file could not be written.</summary>
    void ShowError(string title, string message);

    /// <summary>Asks for a folder, such as a VS Code workspace; null when the user cancelled.</summary>
    string? PickFolder(string title);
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

    /// <summary>Messages shown with <see cref="ShowInfo"/>, as "title: message".</summary>
    public List<string> Infos { get; } = [];

    /// <summary>Errors shown with <see cref="ShowError"/>, as "title: message".</summary>
    public List<string> Errors { get; } = [];

    /// <summary>The folder <see cref="PickFolder"/> returns.</summary>
    public string? Folder { get; set; }

    public void ShowInfo(string title, string message) => Infos.Add($"{title}: {message}");

    public void ShowError(string title, string message) => Errors.Add($"{title}: {message}");

    public string? PickFolder(string title) => Folder;
}
