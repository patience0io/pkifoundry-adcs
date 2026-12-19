namespace PkiFoundryAdcs.Domain;

// The envelope every read-only lab script writes around its payload: how it was collected, where, and whether it worked.

public enum CollectionMode
{
    Offline,
    Connected,
    Hybrid,
    Manual
}

public enum SourceKind
{
    Discovery,
    Human,
    Default
}

public enum CollectionStatus
{
    Ok,
    Partial,
    Failed
}

public sealed class CollectorInfo
{
    public required string ComputerName { get; init; }

    public required string DnsHostName { get; init; }

    public required string Script { get; init; }

    public required string ScriptVersion { get; init; }
}
