-- The roles the PostgreSQL driver's authentication tests log in as; tools/data/servers.py announces the same names
-- and passwords (ROLES) in the servers file, and pg_hba.conf gives each its method. It also installs citext, which the
-- behaviour tests' citext rows use: a behaviour test may not create an extension, since it would outlive the test.
CREATE ROLE darkraise_scram LOGIN PASSWORD 'Darkraise_scram_1';
CREATE ROLE darkraise_password LOGIN PASSWORD 'Darkraise_password_1';
CREATE ROLE darkraise_scram_nfkc LOGIN PASSWORD 'Pässwört_1';
SET password_encryption = 'md5';
CREATE ROLE darkraise_md5 LOGIN PASSWORD 'Darkraise_md5_1';
RESET password_encryption;
GRANT ALL PRIVILEGES ON DATABASE darkraise_test TO darkraise_scram, darkraise_password, darkraise_md5, darkraise_scram_nfkc;
CREATE EXTENSION IF NOT EXISTS citext SCHEMA public;
