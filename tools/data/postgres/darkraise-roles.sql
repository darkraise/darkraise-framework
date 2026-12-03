-- The roles the PostgreSQL driver's authentication tests log in as; tools/data/servers.py announces the same names
-- and passwords (ROLES) in the servers file, and pg_hba.conf gives each its method.
CREATE ROLE darkraise_scram LOGIN PASSWORD 'Darkraise_scram_1';
CREATE ROLE darkraise_password LOGIN PASSWORD 'Darkraise_password_1';
CREATE ROLE darkraise_scram_nfkc LOGIN PASSWORD 'Pässwört_1';
SET password_encryption = 'md5';
CREATE ROLE darkraise_md5 LOGIN PASSWORD 'Darkraise_md5_1';
RESET password_encryption;
GRANT ALL PRIVILEGES ON DATABASE darkraise_test TO darkraise_scram, darkraise_password, darkraise_md5, darkraise_scram_nfkc;
