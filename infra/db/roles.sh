set -eu
echo 'host replication stream all scram-sha-256' >> "$PGDATA/pg_hba.conf"
psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v pw="$LAB_PASSWORD" <<'SQL'
CREATE ROLE stream LOGIN REPLICATION PASSWORD :'pw';
CREATE ROLE reader LOGIN PASSWORD :'pw';
CREATE ROLE writer LOGIN PASSWORD :'pw';
CREATE TABLE public.operations (key text primary key, fingerprint text not null, result jsonb);
CREATE SCHEMA users;
ALTER TABLE public.users SET SCHEMA users;
CREATE ROLE users_rw LOGIN PASSWORD :'pw';
CREATE ROLE users_ro LOGIN PASSWORD :'pw';
GRANT USAGE ON SCHEMA users TO users_ro, users_rw;
GRANT SELECT ON ALL TABLES IN SCHEMA users TO users_ro, users_rw;
GRANT INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA users TO users_rw;
CREATE SCHEMA trips;
ALTER TABLE public.trips SET SCHEMA trips;
ALTER TABLE public.trip_participants SET SCHEMA trips;
CREATE ROLE trips_rw LOGIN PASSWORD :'pw';
CREATE ROLE trips_ro LOGIN PASSWORD :'pw';
GRANT USAGE ON SCHEMA trips TO trips_ro, trips_rw;
GRANT SELECT ON ALL TABLES IN SCHEMA trips TO trips_ro, trips_rw;
GRANT INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA trips TO trips_rw;
CREATE SCHEMA expenses;
ALTER TABLE public.expenses SET SCHEMA expenses;
ALTER TABLE public.expense_consumers SET SCHEMA expenses;
ALTER TABLE public.receipts SET SCHEMA expenses;
ALTER TABLE public.receipt_images SET SCHEMA expenses;
ALTER TABLE public.operations SET SCHEMA expenses;
CREATE ROLE expenses_rw LOGIN PASSWORD :'pw';
CREATE ROLE expenses_ro LOGIN PASSWORD :'pw';
GRANT USAGE ON SCHEMA expenses TO expenses_ro, expenses_rw;
GRANT SELECT ON ALL TABLES IN SCHEMA expenses TO expenses_ro, expenses_rw;
GRANT INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA expenses TO expenses_rw;
ALTER DATABASE :"DBNAME" SET search_path TO users,trips,expenses,public;
SQL
