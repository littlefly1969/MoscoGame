-- Runs once in the official PostgreSQL container on a new data directory.
\getenv app_password MOSCO_DB_PASSWORD
CREATE ROLE mosco LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD :'app_password';
REVOKE ALL ON DATABASE mosco FROM public;
GRANT CONNECT ON DATABASE mosco TO mosco;
REVOKE CREATE ON SCHEMA public FROM public;
GRANT USAGE, CREATE ON SCHEMA public TO mosco;
