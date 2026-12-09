using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace JiraANotion;

public sealed record NotionBoard(string DataSourceId, string TitleColumnName, bool HasMyOwnStatusColumn);

public sealed record NotionCard(string PageId, MirroredJiraFields MirroredFields);

/// <summary>
/// Writes only the columns copied from Jira. The "Mi estado" column is never sent,
/// so whatever you drag in Notion stays as you left it.
/// </summary>
public sealed partial class NotionClient
{
    private const string NotionApiVersion = "2025-09-03";
    private const int CardsPerPage = 100;

    private static readonly IReadOnlyList<(string Name, string Type)> ColumnsCopiedFromJira =
    [
        (NotionColumnNames.JiraKey, "rich_text"),
        (NotionColumnNames.JiraStatus, "select"),
        (NotionColumnNames.Assignee, "rich_text"),
        (NotionColumnNames.Priority, "select"),
        (NotionColumnNames.JiraLink, "url")
    ];

    private readonly ResilientHttpSender httpSender;
    private readonly NotionSettings settings;
    private readonly string apiBaseUrl;

    public NotionClient(ResilientHttpSender httpSender, NotionSettings settings)
    {
        this.httpSender = httpSender;
        this.settings = settings;
        apiBaseUrl = settings.ApiBaseUrl.TrimEnd('/');
    }

    /// <summary>Finds the database, detects its title column and creates any Jira column that is missing.</summary>
    public async Task<NotionBoard> PrepareBoardAsync(CancellationToken cancellationToken)
    {
        string dataSourceId = await ResolveDataSourceIdAsync(cancellationToken);

        using JsonDocument dataSource = await SendAsync(HttpMethod.Get, $"/v1/data_sources/{dataSourceId}", body: null, cancellationToken);
        JsonElement existingColumns = dataSource.RootElement.GetProperty("properties");

        string titleColumnName = FindTitleColumnName(existingColumns);
        await AddMissingJiraColumnsAsync(dataSourceId, existingColumns, cancellationToken);
        bool boardHasMyOwnStatusColumn = existingColumns.TryGetProperty(NotionColumnNames.MyOwnStatus, out _);

        return new NotionBoard(dataSourceId, titleColumnName, boardHasMyOwnStatusColumn);
    }

    public async Task<Dictionary<string, NotionCard>> FetchCardsByJiraKeyAsync(NotionBoard board, CancellationToken cancellationToken)
    {
        var cardsByJiraKey = new Dictionary<string, NotionCard>(StringComparer.OrdinalIgnoreCase);
        string? nextCursor = null;
        bool thereAreMorePages;

        do
        {
            JsonObject queryBody = BuildQueryForCardsWithJiraKey(nextCursor);
            using JsonDocument queryPage = await SendAsync(HttpMethod.Post, $"/v1/data_sources/{board.DataSourceId}/query", queryBody, cancellationToken);
            JsonElement pageRoot = queryPage.RootElement;

            foreach (JsonElement result in pageRoot.GetProperty("results").EnumerateArray())
            {
                bool resultIsACard = JsonReading.OptionalString(result, "object") == "page";
                if (!resultIsACard)
                    continue;

                NotionCard card = ReadCard(result, board.TitleColumnName);
                cardsByJiraKey.TryAdd(card.MirroredFields.JiraKey, card);
            }

            thereAreMorePages = pageRoot.GetProperty("has_more").GetBoolean();
            nextCursor = JsonReading.OptionalString(pageRoot, "next_cursor");
        }
        while (thereAreMorePages);

        return cardsByJiraKey;
    }

    public async Task CreateCardAsync(NotionBoard board, MirroredJiraFields fields, CancellationToken cancellationToken)
    {
        var newPageBody = new JsonObject
        {
            ["parent"] = new JsonObject { ["type"] = "data_source_id", ["data_source_id"] = board.DataSourceId },
            ["properties"] = BuildJiraColumnValues(fields, board.TitleColumnName)
        };

        using JsonDocument _ = await SendAsync(HttpMethod.Post, "/v1/pages", newPageBody, cancellationToken);
    }

    public async Task UpdateCardAsync(NotionBoard board, NotionCard card, MirroredJiraFields fields, CancellationToken cancellationToken)
    {
        var changesBody = new JsonObject { ["properties"] = BuildJiraColumnValues(fields, board.TitleColumnName) };

        using JsonDocument _ = await SendAsync(HttpMethod.Patch, $"/v1/pages/{card.PageId}", changesBody, cancellationToken);
    }

    private async Task<string> ResolveDataSourceIdAsync(CancellationToken cancellationToken)
    {
        string notionId = ExtractNotionId(settings.DatabaseUrlOrId);

        try
        {
            using JsonDocument database = await SendAsync(HttpMethod.Get, $"/v1/databases/{notionId}", body: null, cancellationToken);
            JsonElement dataSources = database.RootElement.GetProperty("data_sources");

            bool databaseHasNoDataSource = dataSources.GetArrayLength() == 0;
            if (databaseHasNoDataSource)
                throw new SyncProblemException("Esa base de datos de Notion no tiene datos todavía. Revisa que el enlace sea el de la base de datos.");

            return dataSources[0].GetProperty("id").GetString()!;
        }
        catch (RemoteServiceException notADatabase) when (notADatabase.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
        {
            // The ID may already be a data source ID (copied from "Manage data sources"); the next call will tell.
            return notionId;
        }
    }

    private static string ExtractNotionId(string databaseUrlOrId)
    {
        string addressWithoutViewPart = databaseUrlOrId.Trim().Split('?', '#')[0].TrimEnd('/');
        string addressWithoutDashes = addressWithoutViewPart.Replace("-", "");
        Match idAtTheEnd = NotionIdAtTheEnd().Match(addressWithoutDashes);

        bool noIdFound = !idAtTheEnd.Success;
        if (noIdFound)
            throw new SyncProblemException("No pude sacar el ID de la base de datos del enlace de Notion. Copia el enlace de la base de datos (••• → Copiar enlace) y pégalo en \"DatabaseUrlOrId\".");

        return idAtTheEnd.Value;
    }

    [GeneratedRegex("[0-9a-fA-F]{32}$")]
    private static partial Regex NotionIdAtTheEnd();

    private static string FindTitleColumnName(JsonElement existingColumns)
    {
        foreach (JsonProperty column in existingColumns.EnumerateObject())
        {
            bool isTheTitleColumn = JsonReading.OptionalString(column.Value, "type") == "title";
            if (isTheTitleColumn)
                return column.Name;
        }

        throw new SyncProblemException("La base de datos de Notion no tiene columna de título (Nombre).");
    }

    private async Task AddMissingJiraColumnsAsync(string dataSourceId, JsonElement existingColumns, CancellationToken cancellationToken)
    {
        var columnsToCreate = new JsonObject();

        foreach ((string columnName, string expectedType) in ColumnsCopiedFromJira)
        {
            bool columnAlreadyExists = existingColumns.TryGetProperty(columnName, out JsonElement existingColumn);
            if (!columnAlreadyExists)
            {
                columnsToCreate[columnName] = BuildEmptyColumnDefinition(expectedType);
                continue;
            }

            string actualType = JsonReading.OptionalString(existingColumn, "type") ?? "desconocido";
            bool columnHasTheWrongType = actualType != expectedType;
            if (columnHasTheWrongType)
                throw new SyncProblemException(
                    $"La columna \"{columnName}\" ya existe en Notion pero es de otro tipo ({actualType}). " +
                    "Bórrala o cámbiale el nombre y el script la creará de nuevo.");
        }

        bool nothingToCreate = columnsToCreate.Count == 0;
        if (nothingToCreate)
            return;

        Console.WriteLine($"Creando en Notion las columnas que faltan: {string.Join(", ", columnsToCreate.Select(column => column.Key))}");
        var schemaChangeBody = new JsonObject { ["properties"] = columnsToCreate };
        using JsonDocument _ = await SendAsync(HttpMethod.Patch, $"/v1/data_sources/{dataSourceId}", schemaChangeBody, cancellationToken);
    }

    private static JsonObject BuildEmptyColumnDefinition(string columnType)
    {
        JsonObject typeSettings = columnType == "select"
            ? new JsonObject { ["options"] = new JsonArray() }
            : new JsonObject();

        return new JsonObject { ["type"] = columnType, [columnType] = typeSettings };
    }

    private static JsonObject BuildQueryForCardsWithJiraKey(string? startCursor)
    {
        var queryBody = new JsonObject
        {
            ["page_size"] = CardsPerPage,
            ["filter"] = new JsonObject
            {
                ["property"] = NotionColumnNames.JiraKey,
                ["rich_text"] = new JsonObject { ["is_not_empty"] = true }
            }
        };

        bool isAFollowingPage = startCursor is not null;
        if (isAFollowingPage)
            queryBody["start_cursor"] = startCursor;

        return queryBody;
    }

    private static JsonObject BuildJiraColumnValues(MirroredJiraFields fields, string titleColumnName) => new()
    {
        [titleColumnName] = new JsonObject { ["title"] = BuildTextValue(fields.Title) },
        [NotionColumnNames.JiraKey] = new JsonObject { ["rich_text"] = BuildTextValue(fields.JiraKey) },
        [NotionColumnNames.JiraStatus] = new JsonObject { ["select"] = BuildOptionValue(fields.JiraStatus) },
        [NotionColumnNames.Assignee] = new JsonObject { ["rich_text"] = BuildTextValue(fields.Assignee) },
        [NotionColumnNames.Priority] = new JsonObject { ["select"] = BuildOptionValue(fields.Priority) },
        [NotionColumnNames.JiraLink] = new JsonObject { ["url"] = fields.JiraUrl }
    };

    private static JsonArray BuildTextValue(string text)
    {
        bool hasNoText = text.Length == 0;
        return hasNoText
            ? new JsonArray()
            : new JsonArray(new JsonObject { ["text"] = new JsonObject { ["content"] = text } });
    }

    private static JsonObject? BuildOptionValue(string optionName)
    {
        bool hasNoOption = optionName.Length == 0;
        return hasNoOption ? null : new JsonObject { ["name"] = optionName };
    }

    private static NotionCard ReadCard(JsonElement page, string titleColumnName)
    {
        string pageId = page.GetProperty("id").GetString()!;
        JsonElement columns = page.GetProperty("properties");

        var mirroredFields = new MirroredJiraFields(
            JiraKey: ReadText(columns, NotionColumnNames.JiraKey, "rich_text"),
            Title: ReadText(columns, titleColumnName, "title"),
            JiraStatus: ReadOptionName(columns, NotionColumnNames.JiraStatus),
            Assignee: ReadText(columns, NotionColumnNames.Assignee, "rich_text"),
            Priority: ReadOptionName(columns, NotionColumnNames.Priority),
            JiraUrl: ReadColumnValueAsString(columns, NotionColumnNames.JiraLink, "url"));

        return new NotionCard(pageId, mirroredFields);
    }

    private static string ReadText(JsonElement columns, string columnName, string textKind)
    {
        bool columnHasTextPieces = columns.TryGetProperty(columnName, out JsonElement column)
                                   && column.TryGetProperty(textKind, out JsonElement textPieces)
                                   && textPieces.ValueKind == JsonValueKind.Array;
        if (!columnHasTextPieces)
            return "";

        return string.Concat(column.GetProperty(textKind).EnumerateArray().Select(piece => JsonReading.OptionalString(piece, "plain_text")));
    }

    private static string ReadOptionName(JsonElement columns, string columnName)
    {
        bool columnExists = columns.TryGetProperty(columnName, out JsonElement column);
        return columnExists ? JsonReading.OptionalNestedString(column, "select", "name") ?? "" : "";
    }

    private static string ReadColumnValueAsString(JsonElement columns, string columnName, string valueKind)
    {
        bool columnExists = columns.TryGetProperty(columnName, out JsonElement column);
        return columnExists ? JsonReading.OptionalString(column, valueKind) ?? "" : "";
    }

    private Task<JsonDocument> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken)
    {
        return httpSender.SendForJsonAsync(BuildRequest, cancellationToken);

        HttpRequestMessage BuildRequest()
        {
            var request = new HttpRequestMessage(method, apiBaseUrl + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.IntegrationToken.Trim());
            request.Headers.Add("Notion-Version", NotionApiVersion);

            bool requestCarriesABody = body is not null;
            if (requestCarriesABody)
                request.Content = new StringContent(body!.ToJsonString(), Encoding.UTF8, "application/json");

            return request;
        }
    }
}
