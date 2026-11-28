using Registries.Api.Verification;

namespace Registries.Tests;

/// <summary>Each mismatch on its own: the clean application V01 is broken in exactly one place.</summary>
public class VerificationServiceTests
{
    private static readonly VerificationService Service = new(TestRegistry.Instance);

    // V01: Renault Clio LJ 11-TAA, owner S-1001, class 8 without claims
    private static readonly VerificationInput CleanV01 = new(
        new DateOnly(2026, 11, 16), "S-1001", "LJ 11-TAA", "SIM00000000000001", 55, new DateOnly(2019, 6, 10),
        new CertificateInput(8, 0, false));

    [Fact]
    public void Clean_application_matches_everything()
    {
        var r = Service.Verify(CleanV01);

        Assert.True(r.VehicleInRegister);
        Assert.Equal((true, true, true), (r.VinMatch, r.ApplicantEligible, r.TechnicalMatch));
        Assert.Equal(7, r.VehicleAge);
        Assert.Equal(8, r.PremiumClass);
        Assert.True(r.CertificateMatch);
        Assert.False(r.CertificateForeignOrUnrecorded);
        Assert.Empty(r.Mismatches);
    }

    [Fact]
    public void Registration_in_lower_case_with_spaces_is_found()
    {
        Assert.True(Service.Verify(CleanV01 with { Registration = "  lj 11-taa " }).VehicleInRegister);
    }

    [Fact]
    public void Different_vin_is_reported_with_both_values()
    {
        var r = Service.Verify(CleanV01 with { Vin = "SIM00000000000009" });

        Assert.False(r.VinMatch);
        var m = Assert.Single(r.Mismatches);
        Assert.Equal(("vin", "SIM00000000000009", "SIM00000000000001", Sources.VehicleRegister),
            (m.Field, m.ApplicationValue, m.RegisterValue, m.Source));
    }

    [Fact]
    public void Unknown_registration_reports_where_the_vin_is_registered()
    {
        var r = Service.Verify(CleanV01 with { Registration = "XX 00-000" });

        Assert.False(r.VehicleInRegister);
        Assert.Null(r.VinMatch);
        Assert.Null(r.VehicleAge);
        var m = Assert.Single(r.Mismatches);
        Assert.Equal(("registration", "XX 00-000", "LJ 11-TAA"), (m.Field, m.ApplicationValue, m.RegisterValue));
    }

    [Fact]
    public void Unknown_registration_and_unknown_vin_has_no_register_value()
    {
        var r = Service.Verify(CleanV01 with { Registration = "XX 00-000", Vin = "UNKNOWN" });

        Assert.Null(Assert.Single(r.Mismatches).RegisterValue);
    }

    [Fact]
    public void Applicant_who_is_neither_owner_nor_user_is_not_eligible()
    {
        var r = Service.Verify(CleanV01 with { CustomerId = "S-0000", Certificate = null });

        Assert.False(r.ApplicantEligible);
        Assert.Equal("customerId", Assert.Single(r.Mismatches).Field);
    }

    [Fact]
    public void Registered_user_is_eligible()
    {
        // V08: Hyundai i30 LJ 18-TAH, owner S-9999 (leasing), registered user S-1008
        var v08 = new VerificationInput(new DateOnly(2026, 11, 16), "S-1008", "LJ 18-TAH", "SIM00000000000008", 88,
            new DateOnly(2022, 1, 20), new CertificateInput(12, 1, false));

        Assert.True(Service.Verify(v08).ApplicantEligible);
    }

    [Theory]
    [InlineData(81, "2019-06-10", "powerKw")]
    [InlineData(55, "2020-06-10", "firstRegistration")]
    public void Technical_data_mismatch(int powerKw, string firstRegistration, string field)
    {
        var r = Service.Verify(CleanV01 with
        {
            PowerKw = powerKw,
            FirstRegistration = DateOnly.Parse(firstRegistration, System.Globalization.CultureInfo.InvariantCulture),
        });

        Assert.False(r.TechnicalMatch);
        Assert.Equal(field, Assert.Single(r.Mismatches).Field);
    }

    [Theory]
    [InlineData(4, 0, "certificate.premiumClass")]
    [InlineData(8, 1, "certificate.claims5Years")]
    public void Certificate_that_differs_from_the_claims_history(int premiumClass, int claims5, string field)
    {
        var r = Service.Verify(CleanV01 with { Certificate = new CertificateInput(premiumClass, claims5, false) });

        Assert.False(r.CertificateMatch);
        Assert.Equal(field, Assert.Single(r.Mismatches).Field);
    }

    [Fact]
    public void Foreign_certificate_is_not_compared_but_marked()
    {
        var r = Service.Verify(CleanV01 with { Certificate = new CertificateInput(1, 0, true) });

        Assert.True(r.CertificateMatch);
        Assert.True(r.CertificateForeignOrUnrecorded);
        Assert.Empty(r.Mismatches);
    }

    [Fact]
    public void Customer_without_claims_record_gets_the_starting_class()
    {
        // V02: new insurance, no record in the claims history and no certificate
        var v02 = new VerificationInput(new DateOnly(2026, 11, 16), "S-1002", "LJ 12-TAB", "SIM00000000000002", 85,
            new DateOnly(2020, 9, 1), null);

        var r = Service.Verify(v02);

        Assert.False(r.ClaimsHistory.Exists);
        Assert.Equal(VerificationService.StartingClass, r.PremiumClass);
        Assert.False(r.CertificateSubmitted);
    }
}
