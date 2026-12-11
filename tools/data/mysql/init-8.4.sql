-- The test users of the MySQL 8.4 server; servers.py announces them in the servers file (MYSQL_ROLES).
-- The image's entrypoint runs this file once, as root, after it has created the darkraise user and database.
SET NAMES utf8mb4;

CREATE USER 'darkraise_sha2'@'%' IDENTIFIED WITH caching_sha2_password BY 'Darkraise_sha2_1' REQUIRE SSL;
CREATE USER 'darkraise_sha2_plain'@'%' IDENTIFIED WITH caching_sha2_password BY 'Darkraise_sha2_plain_1';
CREATE USER 'darkraise_native'@'%' IDENTIFIED WITH mysql_native_password BY 'Darkraise_native_1';
CREATE USER 'darkraise_sha2_utf8'@'%' IDENTIFIED WITH caching_sha2_password BY 'Pässwört_1';
CREATE USER 'darkraise_admin'@'%' IDENTIFIED WITH caching_sha2_password BY 'Darkraise_admin_1';
CREATE USER 'darkraise_role_user'@'%' IDENTIFIED WITH caching_sha2_password BY 'Darkraise_role_user_1';
CREATE USER 'darkraise_create_only'@'%' IDENTIFIED WITH caching_sha2_password BY 'Darkraise_create_only_1';

GRANT ALL PRIVILEGES ON darkraise_test.* TO 'darkraise_sha2'@'%', 'darkraise_sha2_plain'@'%', 'darkraise_native'@'%', 'darkraise_sha2_utf8'@'%', 'darkraise_admin'@'%', 'darkraise_role_user'@'%';
-- The provider's behaviour rows each create and drop a drt_ database; the sample owns darkraise_sample.
GRANT ALL PRIVILEGES ON `drt\_%`.* TO 'darkraise'@'%';
GRANT ALL PRIVILEGES ON darkraise_sample.* TO 'darkraise'@'%';
-- Creates tables in the rows' drt_ databases and cannot drop them: a failed EnsureCreatedAsync's cleanup is denied.
GRANT SELECT, INSERT, UPDATE, DELETE, CREATE, ALTER, INDEX, REFERENCES ON `drt\_%`.* TO 'darkraise_create_only'@'%';
-- No connection-admin privilege: init_connect must still run for the admin login.
GRANT SYSTEM_VARIABLES_ADMIN, RELOAD, BACKUP_ADMIN ON *.* TO 'darkraise_admin'@'%';

-- A role granted to the role user but not set as its default, for SET ROLE.
CREATE ROLE 'darkraise_extra';
GRANT SELECT ON darkraise_test.* TO 'darkraise_extra';
GRANT 'darkraise_extra' TO 'darkraise_role_user'@'%';

GRANT SELECT ON performance_schema.events_transactions_current TO 'darkraise'@'%', 'darkraise_sha2'@'%', 'darkraise_sha2_plain'@'%', 'darkraise_native'@'%', 'darkraise_sha2_utf8'@'%', 'darkraise_admin'@'%', 'darkraise_role_user'@'%', 'darkraise_create_only'@'%';
