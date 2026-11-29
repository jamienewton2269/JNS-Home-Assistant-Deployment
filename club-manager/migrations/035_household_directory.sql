BEGIN;
CREATE TABLE IF NOT EXISTS club.household_creation_audit(
 household_id uuid PRIMARY KEY REFERENCES club.households(id),
 actor uuid NOT NULL REFERENCES club.committee_accounts(id),
 created_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
REVOKE ALL ON club.household_creation_audit FROM PUBLIC,clubmgr,club_api_service;
CREATE OR REPLACE FUNCTION club.api_households(p_bearer text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,club AS $$
BEGIN
 IF NOT club.officer_session_authorized(p_bearer,'members_view') THEN
 RAISE EXCEPTION 'Access denied' USING ERRCODE='42501'; END IF;
 RETURN jsonb_build_object('households',COALESCE((SELECT jsonb_agg(jsonb_build_object('id',h.id,'label',h.label) ORDER BY h.label,h.id) FROM club.households h),'[]'::jsonb),
 'assignments',COALESCE((SELECT jsonb_agg(jsonb_build_object('member_id',p.id,'household_id',p.household_id)) FROM club.member_profiles p WHERE p.household_id IS NOT NULL),'[]'::jsonb));
END $$;
CREATE OR REPLACE FUNCTION club.api_household_create(p_bearer text,p_label text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,club AS $$
DECLARE actor uuid; target uuid;
BEGIN
 IF NOT club.officer_session_authorized(p_bearer,'members_approve') THEN
 RAISE EXCEPTION 'Access denied' USING ERRCODE='42501'; END IF;
 IF COALESCE(length(trim(p_label)),0) NOT BETWEEN 1 AND 120 THEN
 RAISE EXCEPTION 'Invalid household label' USING ERRCODE='22023'; END IF;
 SELECT account_id INTO STRICT actor FROM club.officer_api_sessions
 WHERE bearer_sha256=public.digest(convert_to(p_bearer,'UTF8'),'sha256') AND revoked_at IS NULL AND expires_at>clock_timestamp();
 INSERT INTO club.households(label) VALUES(trim(p_label)) RETURNING id INTO target;
 INSERT INTO club.household_creation_audit(household_id,actor) VALUES(target,actor);
 RETURN jsonb_build_object('created',true,'id',target);
END $$;
REVOKE ALL ON FUNCTION club.api_households(text),club.api_household_create(text,text) FROM PUBLIC,clubmgr,club_authn_service,club_authz_service;
GRANT EXECUTE ON FUNCTION club.api_households(text),club.api_household_create(text,text) TO club_api_service;
COMMIT;
