namespace JiraANotion;

public sealed record SyncSummary(int IssuesInJira, int CardsCreated, int CardsUpdated, int CardsUnchanged, bool BoardHasMyOwnStatusColumn);

/// <summary>One-way copy: Jira → Notion. Reads Jira, writes Notion, never the other way around.</summary>
public sealed class JiraToNotionSynchronizer(JiraClient jiraClient, NotionClient notionClient)
{
    public async Task<SyncSummary> RunOnceAsync(CancellationToken cancellationToken)
    {
        NotionBoard board = await notionClient.PrepareBoardAsync(cancellationToken);
        IReadOnlyList<JiraIssue> issuesInJira = await jiraClient.FetchAllIssuesMatchingJqlAsync(cancellationToken);
        Dictionary<string, NotionCard> cardsByJiraKey = await notionClient.FetchCardsByJiraKeyAsync(board, cancellationToken);

        int cardsCreated = 0, cardsUpdated = 0, cardsUnchanged = 0;

        foreach (JiraIssue issue in issuesInJira)
        {
            MirroredJiraFields fieldsAsInJira = MirroredJiraFields.FromIssue(issue);

            bool cardAlreadyExists = cardsByJiraKey.TryGetValue(issue.Key, out NotionCard? existingCard);
            if (!cardAlreadyExists)
            {
                await notionClient.CreateCardAsync(board, fieldsAsInJira, cancellationToken);
                Console.WriteLine($"  + {issue.Key}  {fieldsAsInJira.Title}");
                cardsCreated++;
                continue;
            }

            bool jiraChangedSinceLastSync = existingCard!.MirroredFields != fieldsAsInJira;
            if (jiraChangedSinceLastSync)
            {
                await notionClient.UpdateCardAsync(board, existingCard, fieldsAsInJira, cancellationToken);
                Console.WriteLine($"  ~ {issue.Key}  {fieldsAsInJira.Title}");
                cardsUpdated++;
            }
            else
            {
                cardsUnchanged++;
            }
        }

        return new SyncSummary(issuesInJira.Count, cardsCreated, cardsUpdated, cardsUnchanged, board.HasMyOwnStatusColumn);
    }
}
