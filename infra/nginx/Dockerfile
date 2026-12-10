# Контекст сборки - корень репозитория (нужен README.md для /documentation)
FROM python:3.12-alpine AS docs
RUN pip install --no-cache-dir markdown==3.7
WORKDIR /docs
COPY README.md infra/nginx/render_docs.py .
RUN python render_docs.py

FROM nginx:1.27-alpine
COPY --from=docs /docs/index.html /usr/share/nginx/html/documentation/index.html
# README.md ссылается на картинки относительным путем "docs/..." - раскладка
# внутри /documentation должна совпадать, иначе <img> в README не грузится.
COPY docs/ /usr/share/nginx/html/documentation/docs/
# Приветственная страница-заглушка на месте будущего SPA (/) - эскизы WebLab#1.
COPY infra/nginx/static/ /usr/share/nginx/html/static/
COPY infra/nginx/nginx.conf /etc/nginx/nginx.conf
COPY infra/nginx/.htpasswd /etc/nginx/.htpasswd
