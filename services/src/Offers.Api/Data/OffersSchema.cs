using Insurance.Common.Data;

namespace Offers.Api.Data;

/// <summary>Schema of the offers database: Data/Migrations/NNNN_*.sql, applied in order at startup.</summary>
public static class OffersSchema
{
    public static readonly MigrationScripts Scripts = new(typeof(OffersSchema).Assembly, "Offers.Api.Data.Migrations.",
        LockKey: 0x4F464652); // "OFFR"
}
