using JiraANotion;

const string SettingsFileName = "appsettings.json";
TimeSpan pauseBetweenNotionRequests = TimeSpan.FromMilliseconds(350); // Notion allows about 3 requests per second
TimeSpan pauseBetweenJiraRequests = TimeSpan.FromMilliseconds(100);

using var stopRequested = new CancellationTokenSource();
Console.CancelKeyPress += (_, keyPress) =>
{
    keyPress.Cancel = true;
    stopRequested.Cancel();
};

SyncSettings settings;
try
{
    settings = SyncSettings.LoadFromFile(FindSettingsFile());
}
catch (SyncProblemException problem)
{
    WriteProblem(problem.Message);
    return 1;
}

using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
var jiraClient = new JiraClient(new ResilientHttpSender(httpClient, "Jira", pauseBetweenJiraRequests), settings.Jira);
var notionClient = new NotionClient(new ResilientHttpSender(httpClient, "Notion", pauseBetweenNotionRequests), settings.Notion);
var synchronizer = new JiraToNotionSynchronizer(jiraClient, notionClient);

while (true)
{
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Sincronizando Jira → Notion…");
    bool syncSucceeded = await TrySyncOnceAsync();

    if (!settings.RunsContinuously)
        return syncSucceeded ? 0 : 1;

    DateTime nextSyncAt = DateTime.Now.AddMinutes(settings.MinutesBetweenSyncs);
    Console.WriteLine($"Próxima sincronización a las {nextSyncAt:HH:mm}. Para salir, presiona Ctrl+C.");
    Console.WriteLine();

    try
    {
        await Task.Delay(TimeSpan.FromMinutes(settings.MinutesBetweenSyncs), stopRequested.Token);
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Listo, detenido.");
        return 0;
    }
}

async Task<bool> TrySyncOnceAsync()
{
    try
    {
        SyncSummary summary = await synchronizer.RunOnceAsync(stopRequested.Token);
        WriteSummary(summary);
        return true;
    }
    catch (SyncProblemException problem)
    {
        WriteProblem(problem.Message);
    }
    catch (HttpRequestException connectionFailure)
    {
        WriteProblem($"No pude conectarme. Revisa tu internet y el \"SiteUrl\" de Jira. ({connectionFailure.Message})");
    }
    catch (TaskCanceledException) when (!stopRequested.IsCancellationRequested)
    {
        WriteProblem("Jira o Notion tardaron demasiado en responder. Se volverá a intentar en la próxima vuelta.");
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine("Sincronización interrumpida.");
    }

    return false;
}

static void WriteSummary(SyncSummary summary)
{
    bool jiraReturnedNothing = summary.IssuesInJira == 0;
    if (jiraReturnedNothing)
        Console.WriteLine("Jira no devolvió ninguna tarea con ese JQL. Revisa la clave del proyecto en appsettings.json.");

    Console.WriteLine($"Listo: {summary.CardsCreated} nuevas, {summary.CardsUpdated} actualizadas, {summary.CardsUnchanged} sin cambios ({summary.IssuesInJira} tareas en Jira).");

    if (!summary.BoardHasMyOwnStatusColumn)
        Console.WriteLine($"Ojo: tu base de datos no tiene la columna \"{NotionColumnNames.MyOwnStatus}\". Créala (tipo Estado) para mover las tarjetas a tu gusto.");
}

static void WriteProblem(string message)
{
    ConsoleColor previousColor = Console.ForegroundColor;
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"Problema: {message}");
    Console.ForegroundColor = previousColor;
}

static string FindSettingsFile()
{
    string fileInCurrentFolder = Path.Combine(Directory.GetCurrentDirectory(), SettingsFileName);
    string fileNextToProgram = Path.Combine(AppContext.BaseDirectory, SettingsFileName);
    return File.Exists(fileInCurrentFolder) ? fileInCurrentFolder : fileNextToProgram;
}
