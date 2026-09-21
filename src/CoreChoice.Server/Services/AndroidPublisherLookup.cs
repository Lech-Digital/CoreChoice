using Google.Apis.AndroidPublisher.v3;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Microsoft.Extensions.Options;

namespace CoreChoice.Server.Services;

/// <summary>The fields of a Google Play product purchase this server makes decisions on.</summary>
internal sealed record PlayPurchase(int PurchaseState, int ConsumptionState, string? OrderId);

/// <summary>
/// Looks a purchase token up with Google, and consumes it. Split from the validator so the rules
/// about which purchase states earn coins can be tested without the Google SDK or a network.
/// </summary>
internal interface IPlayPurchaseLookup
{
    /// <summary>The purchase Google has on record, or <c>null</c> when it knows nothing about the token.</summary>
    Task<PlayPurchase?> GetProductPurchaseAsync(string productId, string purchaseToken, CancellationToken ct = default);

    /// <summary>Consumes the purchase, which also acknowledges it and stops Google's auto-refund clock.</summary>
    Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default);
}

/// <summary>Thin adapter over the Google Play Developer API (androidpublisher v3).</summary>
internal sealed class AndroidPublisherLookup : IPlayPurchaseLookup, IDisposable
{
    private readonly AndroidPublisherService _service;
    private readonly string _packageName;

    public AndroidPublisherLookup(IOptions<PlayOptions> options)
    {
        var settings = options.Value;
        _packageName = settings.PackageName;

        var credential = CredentialFactory
            .FromFile<ServiceAccountCredential>(settings.ServiceAccountJsonPath!)
            .ToGoogleCredential()
            .CreateScoped(AndroidPublisherService.Scope.Androidpublisher);

        _service = new AndroidPublisherService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "CoreChoice",
        });
    }

    public async Task<PlayPurchase?> GetProductPurchaseAsync(
        string productId, string purchaseToken, CancellationToken ct = default)
    {
        try
        {
            var purchase = await _service.Purchases.Products
                .Get(_packageName, productId, purchaseToken)
                .ExecuteAsync(ct);

            return new PlayPurchase(
                purchase.PurchaseState ?? -1,
                purchase.ConsumptionState ?? -1,
                purchase.OrderId);
        }
        catch (Google.GoogleApiException ex) when (
            ex.HttpStatusCode is System.Net.HttpStatusCode.NotFound
                              or System.Net.HttpStatusCode.BadRequest)
        {
            // Google knows this app but not this token. 404 means no such purchase; 400 ("Invalid
            // Value") means the token is not even well-formed. Both mean the same thing here — the
            // purchase is not real — and neither is a server fault. Anything else (401/403
            // permissions, 5xx, network) propagates and is treated as "cannot validate right now".
            return null;
        }
    }

    public Task ConsumeAsync(string productId, string purchaseToken, CancellationToken ct = default) =>
        _service.Purchases.Products.Consume(_packageName, productId, purchaseToken).ExecuteAsync(ct);

    public void Dispose() => _service.Dispose();
}
