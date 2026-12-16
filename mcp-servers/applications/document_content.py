"""Turns customers' files into content a model can read.

PDF pages with a text layer become text (cheaper and exact), pages without one become images. Photos and scans stay as
they are unless they are too large or rotated by EXIF. Files come from customers, so a broken one is reported as
unreadable instead of failing the whole tool call.
"""
from __future__ import annotations

import io
import logging
import threading
from dataclasses import dataclass

import pypdfium2 as pdfium
from PIL import Image, ImageOps

MAX_EDGE = 2000  # px; enough to read a scanned A4 page
MAX_IMAGE_BYTES = 3 * 1024 * 1024
MAX_PIXELS = 100_000_000  # refuse decompression bombs
MAX_PDF_PAGES = 10
MIN_PAGE_TEXT = 40  # characters; fewer (e.g. only a page number) means the page is a scan

log = logging.getLogger("document_content")
_pdfium_lock = threading.Lock()  # pdfium is not thread-safe


@dataclass(frozen=True)
class Text:
    text: str


@dataclass(frozen=True)
class Picture:
    data: bytes
    media_type: str


class Unreadable(Exception):
    pass


def read_content(content: bytes, media_type: str) -> list[Text | Picture]:
    """One part for a text or an image, one part per page for a PDF."""
    try:
        if media_type.startswith("text/plain"):
            return [Text(content.decode("utf-8-sig", errors="replace"))]
        if media_type == "application/pdf":
            with _pdfium_lock:
                return _pdf(content)
        return [_picture(content)]
    except Exception as e:  # noqa: BLE001 - decoders raise many types on broken files
        log.warning("unreadable %s: %s", media_type, e)
        raise Unreadable from e


def _pdf(content: bytes) -> list[Text | Picture]:
    pdf = pdfium.PdfDocument(content)
    try:
        parts = [_page(pdf[i]) for i in range(min(len(pdf), MAX_PDF_PAGES))]
        if len(pdf) > MAX_PDF_PAGES:
            parts.append(Text(f"[{len(pdf) - MAX_PDF_PAGES} more pages are not shown]"))
        return parts
    finally:
        pdf.close()


def _page(page: pdfium.PdfPage) -> Text | Picture:
    text = page.get_textpage().get_text_bounded().replace("\r\n", "\n").strip()
    if len("".join(text.split())) >= MIN_PAGE_TEXT:
        return Text(text)
    scale = min(200 / 72, MAX_EDGE / max(page.get_size()))
    return _jpeg(page.render(scale=scale).to_pil())


def _picture(content: bytes) -> Picture:
    with Image.open(io.BytesIO(content), formats=["JPEG", "PNG"]) as image:
        if image.width * image.height > MAX_PIXELS:
            raise ValueError(f"image too large: {image.size}")
        image.load()
        rotated = image.getexif().get(0x0112, 1) != 1
        if not rotated and max(image.size) <= MAX_EDGE and len(content) <= MAX_IMAGE_BYTES:
            return Picture(content, Image.MIME[image.format])
        return _jpeg(ImageOps.exif_transpose(image))


def _jpeg(image: Image.Image) -> Picture:
    image = image.convert("RGB")
    image.thumbnail((MAX_EDGE, MAX_EDGE))
    buffer = io.BytesIO()
    image.save(buffer, "JPEG", quality=90)
    return Picture(buffer.getvalue(), "image/jpeg")
