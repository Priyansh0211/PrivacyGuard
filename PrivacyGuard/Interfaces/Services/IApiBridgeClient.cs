using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>Sends one signed request to an API Bridge source and reads its answer.</summary>
    public interface IApiBridgeClient
    {
        Task<ApiBridgeCallResult> SendAsync(string endpointUrl, byte[] secret, ApiBridgeOutboundRequest request,
            CancellationToken cancellationToken);
    }
}
