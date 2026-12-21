using Insurance.Common.Data;

namespace Applications.Api.Data;

/// <summary>Schema of the applications database: Data/Migrations/NNNN_*.sql, applied in order at startup.</summary>
public static class ApplicationsSchema
{
    public static readonly MigrationScripts Scripts = new(typeof(ApplicationsSchema).Assembly, "Applications.Api.Data.Migrations.",
        LockKey: 0x41505053); // "APPS"
}
