using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JiraANotion;

public sealed record JiraIssue(string Key, string Summary, string StatusName, string AssigneeName, string PriorityName, string BrowseUrl);

/// <summary>Only reads from Jira. Nothing in this class can change anything in Jira.</summary>
public sealed class JiraClient
{
    private const int IssuesPerPage = 100;
    private const string UnassignedLabel = "Sin asignar";
    private static readonly string[] FieldsWeNeed = ["summary", "status", "assignee", "priority"];

    private readonly ResilientHttpSender httpSender;
    private readonly JiraSettings settings;
    private readonly string siteUrlWithoutTrailingSlash;
    private readonly AuthenticationHeaderValue emailAndTokenCredentials;

    public JiraClient(ResilientHttpSender httpSender, JiraSettings settings)
    {
        this.httpSender = httpSender;
        this.settings = settings;
        siteUrlWithoutTrailingSlash = settings.SiteUrl.Trim().TrimEnd('/');

        string emailAndToken = $"{settings.Email.Trim()}:{settings.ApiToken.Trim()}";
        emailAndTokenCredentials = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(emailAndToken)));
    }

    public async Task<IReadOnlyList<JiraIssue>> FetchAllIssuesMatchingJqlAsync(CancellationToken cancellationToken)
    {
        var issues = new List<JiraIssue>();
        string? nextPageToken = null;
        bool thereAreMorePages;

        do
        {
            string? tokenForThisPage = nextPageToken;
            using JsonDocument searchPage = await httpSender.SendForJsonAsync(() => BuildSearchRequest(tokenForThisPage), cancellationToken);
            JsonElement pageRoot = searchPage.RootElement;

            foreach (JsonElement issueElement in pageRoot.GetProperty("issues").EnumerateArray())
                issues.Add(ConvertToJiraIssue(issueElement));

            nextPageToken = JsonReading.OptionalString(pageRoot, "nextPageToken");
            bool jiraSaysThisIsTheLastPage = pageRoot.TryGetProperty("isLast", out JsonElement isLast) && isLast.ValueKind == JsonValueKind.True;
            bool jiraGaveUsAWayToContinue = nextPageToken is not null;
            thereAreMorePages = !jiraSaysThisIsTheLastPage && jiraGaveUsAWayToContinue;
        }
        while (thereAreMorePages);

        return issues;
    }

    private HttpRequestMessage BuildSearchRequest(string? nextPageToken)
    {
        var searchBody = new JsonObject
        {
            ["jql"] = settings.Jql,
            ["fields"] = new JsonArray(FieldsWeNeed.Select(field => (JsonNode)field).ToArray()),
            ["maxResults"] = IssuesPerPage
        };

        bool isAFollowingPage = nextPageToken is not null;
        if (isAFollowingPage)
            searchBody["nextPageToken"] = nextPageToken;

        var request = new HttpRequestMessage(HttpMethod.Post, $"{siteUrlWithoutTrailingSlash}/rest/api/3/search/jql")
        {
            Content = new StringContent(searchBody.ToJsonString(), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = emailAndTokenCredentials;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private JiraIssue ConvertToJiraIssue(JsonElement issueElement)
    {
        string key = issueElement.GetProperty("key").GetString() ?? "";
        JsonElement fields = issueElement.GetProperty("fields");

        string summary = JsonReading.OptionalString(fields, "summary") ?? "";
        string statusName = JsonReading.OptionalNestedString(fields, "status", "name") ?? "";
        string assigneeName = JsonReading.OptionalNestedString(fields, "assignee", "displayName") ?? UnassignedLabel;
        string priorityName = JsonReading.OptionalNestedString(fields, "priority", "name") ?? "";

        return new JiraIssue(key, summary, statusName, assigneeName, priorityName, $"{siteUrlWithoutTrailingSlash}/browse/{key}");
    }
}
