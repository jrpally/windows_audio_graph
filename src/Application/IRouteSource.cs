namespace AudioInspector;

internal sealed record RouteSample(string EndpointId, string EndpointName, string SessionId,
    string OwnerPid, string State, string Association, string MeterStatus, Signal Signal);

internal record EndpointNotice(string Id,string Action,string Detail,DateTime TimeUtc);
internal sealed record RouteFrame(IReadOnlyList<RouteSample> Routes, IReadOnlyList<string> Gaps, bool RefreshOwners,EndpointNotice[]? Notices=null);

internal interface IRouteSource {
    IAsyncEnumerable<RouteFrame> Read(CancellationToken cancellation);
}
