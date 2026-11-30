using System.Text.Json;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Health;

namespace GrampsWeb.Mcp.Client;

/// <summary>
/// Checks the tree selected by the write's bearer token, including on an authenticated retry. Metadata is
/// read once per token through <see cref="GrampsMetadataCache"/>; every write still evaluates it.
/// </summary>
internal sealed class GrampsTreeWriteHandler(GrampsConfig config, GrampsMetadataCache metadataCache) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Get || request.Method == HttpMethod.Head || request.Method == HttpMethod.Options)
            return await base.SendAsync(request, cancellationToken);

        var accessToken = request.Headers.Authorization?.Parameter;
        var metadata = metadataCache.Get(accessToken);
        if (metadata is null)
        {
            using var check = new HttpRequestMessage(HttpMethod.Get, new Uri(request.RequestUri!, "/api/metadata/"));
            check.Headers.Authorization = request.Headers.Authorization;
            foreach (var product in request.Headers.UserAgent)
                check.Headers.UserAgent.Add(product);

            var response = await base.SendAsync(check, cancellationToken);
            // Let GrampsApiClient refresh a rejected token. The retried write passes through this check again.
            if (await GrampsAuthTokenProvider.IsRejectedAccessTokenAsync(response))
                return response;
            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException(
                        $"Writes are blocked. Could not verify GRAMPS_TREE_ID '{config.TreeId}' because Gramps Web metadata returned HTTP {(int)response.StatusCode}.");

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                try
                {
                    metadata = GrampsServerMetadata.Parse(body);
                }
                catch (JsonException ex)
                {
                    throw new InvalidOperationException(
                        $"Writes are blocked. Gramps Web returned invalid metadata for GRAMPS_TREE_ID '{config.TreeId}'.", ex);
                }
            }

            if (accessToken is not null)
                metadataCache.Set(accessToken, metadata);
        }

        var status = GrampsConnectivityStatus.FromMetadata(config, metadata);
        if (!status.IsHealthy)
            throw new InvalidOperationException(status.Error);

        return await base.SendAsync(request, cancellationToken);
    }
}
