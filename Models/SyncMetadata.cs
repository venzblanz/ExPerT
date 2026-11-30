namespace ExPerT.Models;

public class SyncMetadata
{
    public int Id { get; set; } = 1;
    public DateTime? LastPullAtUtc { get; set; }
    public DateTime? LastSuccessfulSyncAtUtc { get; set; }
    public string? LastSyncError { get; set; }
}
