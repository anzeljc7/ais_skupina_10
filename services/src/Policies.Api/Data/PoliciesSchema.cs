using Insurance.Common.Data;

namespace Policies.Api.Data;

/// <summary>Schema of the policies database: Data/Migrations/NNNN_*.sql, applied in order at startup.</summary>
public static class PoliciesSchema
{
    public static readonly MigrationScripts Scripts = new(typeof(PoliciesSchema).Assembly, "Policies.Api.Data.Migrations.",
        LockKey: 0x504F4C49); // "POLI"
}
