# Контекст сборки - корень репозитория (нужен README.md для /documentation)
FROM python:3.12-alpine AS docs
RUN pip install --no-cache-dir markdown==3.7
WORKDIR /docs
COPY README.md .
RUN python -c "import markdown, pathlib; \
body = markdown.markdown(pathlib.Path('README.md').read_text(encoding='utf-8'), extensions=['tables', 'fenced_code']); \
style = '<style>img{max-width:25%;height:auto;display:block;}</style>'; \
page = '<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>TripSplit - README (WebLab#1)</title>' + style + '</head><body>' + body + '</body></html>'; \
pathlib.Path('index.html').write_text(page, encoding='utf-8')"

FROM nginx:1.27-alpine
COPY --from=docs /docs/index.html /usr/share/nginx/html/documentation/index.html
# README.md ссылается на картинки относительным путем "docs/..." - раскладка
# внутри /documentation должна совпадать, иначе <img> в README не грузится.
COPY docs/ /usr/share/nginx/html/documentation/docs/
COPY infra/nginx/nginx.conf /etc/nginx/nginx.conf
COPY infra/nginx/.htpasswd /etc/nginx/.htpasswd
