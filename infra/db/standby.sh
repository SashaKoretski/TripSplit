set -eu
if [ ! -s "$PGDATA/PG_VERSION" ]; then
  chown postgres "$PGDATA"
  chmod 700 "$PGDATA"
  su-exec postgres pg_basebackup -h postgres -U stream -D "$PGDATA" -R -X stream
fi
exec docker-entrypoint.sh postgres
