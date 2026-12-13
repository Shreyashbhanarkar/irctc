-- RDS bootstrap, run by the db-init hook as the master user before migrations.
-- Same shape as deploy/docker/postgres/init.sql: one schema + login role per
-- service, each confined to its own schema. Passwords come in as psql
-- variables from the app secret, and are re-applied on every run (rotation).
\set ON_ERROR_STOP on

CREATE EXTENSION IF NOT EXISTS citext;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

SELECT format('CREATE ROLE %I LOGIN', svc || '_svc')
FROM unnest(ARRAY['identity', 'catalog', 'booking', 'payment']) AS svc
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = svc || '_svc')
\gexec

ALTER ROLE identity_svc PASSWORD :'identity_pw';
ALTER ROLE catalog_svc PASSWORD :'catalog_pw';
ALTER ROLE booking_svc PASSWORD :'booking_pw';
ALTER ROLE payment_svc PASSWORD :'payment_pw';

-- The RDS master is not a superuser: it needs membership to create schemas owned by these roles.
SELECT format('GRANT %I TO CURRENT_USER', svc || '_svc') FROM unnest(ARRAY['identity', 'catalog', 'booking', 'payment']) AS svc
\gexec

SELECT format('CREATE SCHEMA IF NOT EXISTS %I AUTHORIZATION %I', svc, svc || '_svc') FROM unnest(ARRAY['identity', 'catalog', 'booking', 'payment']) AS svc
\gexec
SELECT format('ALTER ROLE %I SET search_path = %I, public', svc || '_svc', svc) FROM unnest(ARRAY['identity', 'catalog', 'booking', 'payment']) AS svc
\gexec
SELECT format('REVOKE ALL ON SCHEMA %I FROM PUBLIC', svc) FROM unnest(ARRAY['identity', 'catalog', 'booking', 'payment']) AS svc
\gexec

REVOKE CREATE ON SCHEMA public FROM PUBLIC;
