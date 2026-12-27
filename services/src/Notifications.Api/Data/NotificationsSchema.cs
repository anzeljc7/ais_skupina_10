using Insurance.Common.Data;

namespace Notifications.Api.Data;

/// <summary>Schema of the notifications database: Data/Migrations/NNNN_*.sql, applied in order at startup.</summary>
public static class NotificationsSchema
{
    public static readonly MigrationScripts Scripts = new(typeof(NotificationsSchema).Assembly, "Notifications.Api.Data.Migrations.",
        LockKey: 0x4E4F5449); // "NOTI"
}
