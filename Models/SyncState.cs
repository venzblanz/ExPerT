namespace ExPerT.Models;

public enum SyncState
{
    PendingUpsert = 0,
    PendingDelete = 1,
    Synced = 2
}
