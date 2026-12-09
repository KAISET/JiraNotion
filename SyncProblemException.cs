using System.Net;

namespace JiraANotion;

/// <summary>A problem the user can fix (bad token, wrong link, wrong column type). Its message is shown as-is.</summary>
public class SyncProblemException(string friendlyMessage) : Exception(friendlyMessage);

public sealed class RemoteServiceException : SyncProblemException
{
    private const int MaximumResponseCharactersToShow = 400;

    public HttpStatusCode StatusCode { get; }

    public RemoteServiceException(string serviceName, HttpStatusCode statusCode, string responseBody)
        : base(BuildFriendlyMessage(serviceName, statusCode, responseBody))
    {
        StatusCode = statusCode;
    }

    private static string BuildFriendlyMessage(string serviceName, HttpStatusCode statusCode, string responseBody)
    {
        string hint = (serviceName, statusCode) switch
        {
            ("Jira", HttpStatusCode.Unauthorized) =>
                "Jira no aceptó tu correo o tu token. Revisa \"Email\" y \"ApiToken\" en appsettings.json.",
            ("Notion", HttpStatusCode.Unauthorized) =>
                "Notion no aceptó tu token. Revisa \"IntegrationToken\" en appsettings.json.",
            ("Notion", HttpStatusCode.NotFound) =>
                "Notion no encuentra la base de datos. Revisa el enlace y que le hayas dado acceso a tu conexión (••• → Conexiones → + Agregar conexión).",
            ("Jira", HttpStatusCode.BadRequest) =>
                "Jira no entendió la búsqueda. Revisa el \"Jql\" en appsettings.json (por ejemplo, la clave del proyecto).",
            (_, HttpStatusCode.Forbidden) =>
                $"{serviceName} dice que no tienes permiso para hacer esto.",
            _ =>
                $"{serviceName} respondió con un error."
        };

        string shortenedResponse = responseBody.Length > MaximumResponseCharactersToShow
            ? responseBody[..MaximumResponseCharactersToShow] + "…"
            : responseBody;

        return $"{hint}{Environment.NewLine}   (Código {(int)statusCode}: {shortenedResponse})";
    }
}
