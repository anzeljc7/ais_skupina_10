"""Conversion of customers' files for the model."""
from __future__ import annotations

import io

import pytest
from PIL import Image

from applications import document_content
from applications.document_content import MAX_EDGE, MAX_PDF_PAGES, Picture, Text, Unreadable, read_content


def image(size, format_="JPEG", **options) -> bytes:
    buffer = io.BytesIO()
    Image.new("RGB", size, "red").save(buffer, format_, **options)
    return buffer.getvalue()


def size_of(part: Picture) -> tuple[int, int]:
    return Image.open(io.BytesIO(part.data)).size


@pytest.mark.parametrize(("format_", "media_type"), [("JPEG", "image/jpeg"), ("PNG", "image/png")])
def test_small_image_is_passed_unchanged(format_, media_type):
    original = image((1500, 1000), format_)
    assert read_content(original, media_type) == [Picture(original, media_type)]


def test_large_image_is_reduced():
    part, = read_content(image((6000, 3000)), "image/jpeg")
    assert size_of(part) == (MAX_EDGE, MAX_EDGE // 2)


def test_rotated_photo_is_turned_upright():
    exif = Image.Exif()
    exif[0x0112] = 6  # taken with the phone upright
    part, = read_content(image((400, 300), exif=exif), "image/jpeg")
    assert size_of(part) == (300, 400)


def test_declared_type_is_not_trusted():
    part, = read_content(image((10, 10), "PNG"), "image/jpeg")
    assert part.media_type == "image/png"


def test_long_scanned_pdf_is_cut():
    pages = [Image.new("RGB", (300, 400), "white") for _ in range(MAX_PDF_PAGES + 2)]
    buffer = io.BytesIO()
    pages[0].save(buffer, "PDF", save_all=True, append_images=pages[1:])
    parts = read_content(buffer.getvalue(), "application/pdf")
    assert [type(p) for p in parts] == [Picture] * MAX_PDF_PAGES + [Text]
    assert "2 more pages" in parts[-1].text


def test_image_with_too_many_pixels_is_unreadable(monkeypatch):
    monkeypatch.setattr(document_content, "MAX_PIXELS", 99)
    with pytest.raises(Unreadable):
        read_content(image((10, 10)), "image/jpeg")


@pytest.mark.parametrize("media_type", ["image/jpeg", "image/png", "application/pdf"])
def test_broken_file_is_unreadable(media_type):
    with pytest.raises(Unreadable):
        read_content(b"not a real file", media_type)
