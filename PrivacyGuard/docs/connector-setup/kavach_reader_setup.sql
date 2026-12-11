/* =====================================================================================
   Kavach Direct DB connector - read-only login for the customer's DBA
   Run ONE section, on the database Kavach should scan. Replace the password and the
   database name. Do not reuse an existing application or admin login.

   The write login (kavach_writer) is created later, only after the DPO approves the
   mapping, with UPDATE/DELETE on the mapped tables only.

   Also allow Kavach's static outbound IP in the database firewall, and keep TLS on.
   ===================================================================================== */


/* ------------------------------- SQL Server ------------------------------------------ */
-- In master:
CREATE LOGIN kavach_reader WITH PASSWORD = 'Use-A-Long-Random-Password-Here!', CHECK_POLICY = ON;
GO
-- In the target database (e.g. SIS_DB):
USE [SIS_DB];
GO
CREATE USER kavach_reader FOR LOGIN kavach_reader;
ALTER ROLE db_datareader ADD MEMBER kavach_reader;   -- read rows (sample checks, live DSAR reads)
GRANT VIEW DEFINITION TO kavach_reader;              -- read schema metadata
GRANT VIEW DATABASE STATE TO kavach_reader;          -- approximate row counts
GO
-- To limit Kavach to one schema instead of the whole database, replace db_datareader with:
--   GRANT SELECT ON SCHEMA::student TO kavach_reader;


/* --------------------------------- MySQL / MariaDB ----------------------------------- */
-- '%' can be narrowed to Kavach's IP, e.g. 'kavach_reader'@'203.0.113.10'
CREATE USER 'kavach_reader'@'%' IDENTIFIED BY 'Use-A-Long-Random-Password-Here!' REQUIRE SSL;
GRANT SELECT, SHOW VIEW ON hostel_db.* TO 'kavach_reader'@'%';
FLUSH PRIVILEGES;


/* ----------------------------------- PostgreSQL -------------------------------------- */
CREATE ROLE kavach_reader WITH LOGIN PASSWORD 'Use-A-Long-Random-Password-Here!';
GRANT CONNECT ON DATABASE library_db TO kavach_reader;
\c library_db
GRANT USAGE ON SCHEMA public TO kavach_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO kavach_reader;
ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT ON TABLES TO kavach_reader;  -- tables created later
-- In pg_hba.conf use "hostssl" (not "host") for this user so only TLS connections are accepted.
