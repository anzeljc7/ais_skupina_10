"""The reference for the .NET services must be exported from the current calculator and data."""
import export_reference


def test_service_reference_is_up_to_date():
    assert export_reference.TARGET.read_text(encoding="utf-8") == export_reference.text(), \
        "run: python export_reference.py"


def test_reference_covers_all_offers():
    r = export_reference.build()
    assert len(r["premiums"]) == 32
    assert len(r["claimsHistory"]) == 35  # without V13 (customer does not respond)
