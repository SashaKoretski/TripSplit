set -eu
echo 'host replication stream all scram-sha-256' >> "$PGDATA/pg_hba.conf"
psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v pw="$LAB_PASSWORD" <<'SQL'
CREATE ROLE stream LOGIN REPLICATION PASSWORD :'pw';
CREATE ROLE reader LOGIN PASSWORD :'pw';
CREATE ROLE writer LOGIN PASSWORD :'pw';
GRANT SELECT ON ALL TABLES IN SCHEMA public TO reader, writer;
GRANT INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO writer;
SQL
