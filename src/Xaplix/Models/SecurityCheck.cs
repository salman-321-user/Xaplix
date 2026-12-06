using System.Windows.Input;

namespace Xaplix.Models;

public enum CheckStatus
{
    Unknown,
    Good,
    Warning,
    Bad,
}

/// <summary>The result of one security check.</summary>
public sealed class SecurityCheck
{
    public SecurityCheck(string title, CheckStatus status, string detail, string? actionText = null, string? actionKey = null)
    {
        Title = title;
        Status = status;
        Detail = detail;
        ActionText = actionText;
        ActionKey = actionKey;
    }

    public string Title { get; }
    public CheckStatus Status { get; }
    public string Detail { get; }
    public string? ActionText { get; }

    /// <summary>
    /// What the action button does: "open:&lt;target&gt;" opens a program or settings page,
    /// "fix:&lt;name&gt;" applies a fix, "defender:&lt;command&gt;" runs Microsoft Defender.
    /// </summary>
    public string? ActionKey { get; }

    public ICommand? ActionCommand { get; set; }

    public bool HasAction => ActionCommand is not null && !string.IsNullOrEmpty(ActionText);
}
