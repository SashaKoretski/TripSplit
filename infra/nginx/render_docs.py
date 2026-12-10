import pathlib
import re

import markdown

SOURCE = pathlib.Path("README.md")
OUTPUT = pathlib.Path("index.html")

STYLE = "<style>img{max-width:300px;height:auto;display:block;}</style>"


def wrap_images_with_link(html: str) -> str:
    # Картинки намеренно уменьшены (разное исходное разрешение - от 776px
    # до 5000px, фиксированный max-width делает их одинаково компактными) -
    # клик открывает оригинал в полном размере в новой вкладке.
    pattern = re.compile(r'(<img [^>]*src="([^"]+)"[^>]*/?>)')
    return pattern.sub(r'<a href="\2" target="_blank">\1</a>', html)


def main() -> None:
    body = markdown.markdown(
        SOURCE.read_text(encoding="utf-8"),
        extensions=["tables", "fenced_code"],
    )
    body = wrap_images_with_link(body)
    page = (
        "<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
        "<title>TripSplit - README (WebLab#1)</title>" + STYLE + "</head>"
        "<body>" + body + "</body></html>"
    )
    OUTPUT.write_text(page, encoding="utf-8")


if __name__ == "__main__":
    main()
