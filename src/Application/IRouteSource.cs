namespace AudioInspector;

internal sealed record RouteSample(string EndpointId, string EndpointName, string SessionId,
    string OwnerPid, string State, string Association, string MeterStatus, Signal Signal);

internal sealed record RouteFrame(IReadOnlyList<RouteSample> Routes, IReadOnlyList<string> Gaps, bool RefreshOwners);

internal interface IRouteSource {
    IAsyncEnumerable<RouteFrame> Read(CancellationToken cancellation);
}
