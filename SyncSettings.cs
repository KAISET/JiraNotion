using System.Text.Json;

namespace JiraANotion;

public sealed class SyncSettings
{
    private const string PlaceholderMarker = "PEGA_AQUI";
    private const string ExampleSiteMarker = "TU-EMPRESA";

    public JiraSettings Jira { get; init; } = new();
    public NotionSettings Notion { get; init; } = new();
    public int MinutesBetweenSyncs { get; init; }

    public bool RunsContinuously => MinutesBetweenSyncs > 0;

    public static SyncSettings LoadFromFile(string settingsFilePath)
    {
        bool settingsFileIsMissing = !File.Exists(settingsFilePath);
        if (settingsFileIsMissing)
            throw new SyncProblemException($"No encontré el archivo de configuración: {settingsFilePath}");

        var lenientJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        SyncSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<SyncSettings>(File.ReadAllText(settingsFilePath), lenientJsonOptions)
                       ?? throw new SyncProblemException("El archivo appsettings.json está vacío.");
        }
        catch (JsonException invalidJson)
        {
            throw new SyncProblemException($"appsettings.json tiene un error de formato (¿falta una coma o unas comillas?): {invalidJson.Message}");
        }

        settings.EnsureEverythingIsFilledIn();
        return settings;
    }

    private void EnsureEverythingIsFilledIn()
    {
        var valuesToCheck = new Dictionary<string, string>
        {
            ["Jira → SiteUrl"] = Jira.SiteUrl,
            ["Jira → Email"] = Jira.Email,
            ["Jira → ApiToken"] = Jira.ApiToken,
            ["Jira → Jql"] = Jira.Jql,
            ["Notion → IntegrationToken"] = Notion.IntegrationToken,
            ["Notion → DatabaseUrlOrId"] = Notion.DatabaseUrlOrId
        };

        List<string> fieldsStillPending = valuesToCheck
            .Where(field => IsStillPending(field.Value))
            .Select(field => field.Key)
            .ToList();

        bool someFieldsAreStillPending = fieldsStillPending.Count > 0;
        if (someFieldsAreStillPending)
            throw new SyncProblemException(
                "Falta completar estos datos en appsettings.json:" + Environment.NewLine +
                string.Join(Environment.NewLine, fieldsStillPending.Select(field => $"   - {field}")));
    }

    private static bool IsStillPending(string value)
    {
        bool isEmpty = string.IsNullOrWhiteSpace(value);
        bool stillHasTemplateText = value.Contains(PlaceholderMarker) || value.Contains(ExampleSiteMarker);
        return isEmpty || stillHasTemplateText;
    }
}

public sealed class JiraSettings
{
    public string SiteUrl { get; init; } = "";
    public string Email { get; init; } = "";
    public string ApiToken { get; init; } = "";
    public string Jql { get; init; } = "";
}

public sealed class NotionSettings
{
    public string IntegrationToken { get; init; } = "";
    public string DatabaseUrlOrId { get; init; } = "";

    /// <summary>Only changed for local testing against a fake server.</summary>
    public string ApiBaseUrl { get; init; } = "https://api.notion.com";
}
