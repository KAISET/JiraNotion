namespace JiraANotion;

public static class NotionColumnNames
{
    public const string JiraKey = "Clave Jira";
    public const string JiraStatus = "Estado Jira";
    public const string Assignee = "Responsable";
    public const string Priority = "Prioridad";
    public const string JiraLink = "Enlace Jira";

    /// <summary>Your own column for dragging cards. The script never reads or writes it.</summary>
    public const string MyOwnStatus = "Mi estado";
}

/// <summary>
/// The values copied from Jira onto a Notion card, already in the form Notion stores them,
/// so a card read back from Notion can be compared with "==" to know whether Jira changed.
/// </summary>
public sealed record MirroredJiraFields(string JiraKey, string Title, string JiraStatus, string Assignee, string Priority, string JiraUrl)
{
    private const int MaximumNotionTextLength = 2000;
    private const int MaximumNotionOptionLength = 100;

    public static MirroredJiraFields FromIssue(JiraIssue issue) => new(
        JiraKey: issue.Key,
        Title: ToNotionText(issue.Summary),
        JiraStatus: ToNotionOptionName(issue.StatusName),
        Assignee: ToNotionText(issue.AssigneeName),
        Priority: ToNotionOptionName(issue.PriorityName),
        JiraUrl: issue.BrowseUrl);

    private static string ToNotionText(string text)
    {
        string trimmedText = text.Trim();
        bool isTooLongForNotion = trimmedText.Length > MaximumNotionTextLength;
        return isTooLongForNotion ? trimmedText[..MaximumNotionTextLength] : trimmedText;
    }

    /// <summary>Notion option names cannot contain commas and are limited to 100 characters.</summary>
    private static string ToNotionOptionName(string name)
    {
        string nameWithoutCommas = name.Replace(", ", " ").Replace(',', ' ').Trim();
        bool isTooLongForNotion = nameWithoutCommas.Length > MaximumNotionOptionLength;
        return isTooLongForNotion ? nameWithoutCommas[..MaximumNotionOptionLength] : nameWithoutCommas;
    }
}
