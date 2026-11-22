namespace CasCap.Client.Constants;

/// <summary>Same-origin, app-authorized document catalogue routes.</summary>
public static class DocumentCatalogueRoutes
{
    /// <summary>Gets the paged document and current-job catalogue route.</summary>
    public const string Documents = AdministrationRoutes.App + "/documents";

    /// <summary>Gets the application-scoped durable source synchronization route.</summary>
    public const string Synchronization = Documents + "/synchronization";

    /// <summary>Gets the document-policy mutation route.</summary>
    public const string Policy = Documents + "/{collectionId}/{documentId}/policy";

    /// <summary>Formats the app-qualified document-policy route.</summary>
    public static string PolicyPath(string appId, string collectionId, string documentId) =>
        AdministrationRoutes.Format(Policy, appId)
            .Replace("{collectionId}", Uri.EscapeDataString(collectionId), StringComparison.Ordinal)
            .Replace("{documentId}", Uri.EscapeDataString(documentId), StringComparison.Ordinal);
}
