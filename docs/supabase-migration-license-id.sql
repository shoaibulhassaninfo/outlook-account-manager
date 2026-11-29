-- Outlook AM — License System: migration 1 (2026-11-29, v0.20)
-- Run AFTER supabase-schema.sql, in Supabase Dashboard → SQL Editor.
-- Why: the heartbeat RPC marks an install as keyed ONLY when it
-- receives a license_id — but activate_license / validate_license did
-- not return the license id, so the app could never send one and
-- keyed users would have been counted as unkeyed. This migration adds
-- license_id to both functions' return rows. Nothing else changes.
-- Safe to re-run (DROP + CREATE). NOTE: CREATE OR REPLACE alone FAILS
-- here (error 42P13) because the return type changes — Postgres needs
-- the old function dropped first, so both functions are dropped below.

drop function if exists public.activate_license(text, text, text);
drop function if exists public.validate_license(text, text);

create or replace function public.activate_license(p_key text, p_hwid text, p_device_name text)
returns table (ok boolean, reason text, device_limit int, devices_used int, expires_at timestamptz, license_id uuid)
language plpgsql security definer as $$
declare
  v_lic public.licenses%rowtype;
  v_used int;
begin
  select * into v_lic from public.licenses where key_code = upper(trim(p_key));
  if not found then
    return query select false, 'invalid'::text, 0, 0, null::timestamptz, null::uuid; return;
  end if;
  if v_lic.status = 'revoked' then
    return query select false, 'revoked'::text, v_lic.device_limit, 0, v_lic.expires_at, v_lic.id; return;
  end if;
  if v_lic.expires_at is not null and v_lic.expires_at < now() then
    return query select false, 'expired'::text, v_lic.device_limit, 0, v_lic.expires_at, v_lic.id; return;
  end if;

  update public.devices set last_seen = now(), device_name = p_device_name
    where license_id = v_lic.id and hwid = p_hwid;

  if not found then
    select count(*) into v_used from public.devices where license_id = v_lic.id;
    if v_used >= v_lic.device_limit then
      return query select false, 'limit_reached'::text, v_lic.device_limit, v_used, v_lic.expires_at, v_lic.id; return;
    end if;
    insert into public.devices (license_id, hwid, device_name) values (v_lic.id, p_hwid, p_device_name);
    v_used := v_used + 1;
  else
    select count(*) into v_used from public.devices where license_id = v_lic.id;
  end if;

  return query select true, 'ok'::text, v_lic.device_limit, v_used, v_lic.expires_at, v_lic.id;
end;
$$;

create or replace function public.validate_license(p_key text, p_hwid text)
returns table (ok boolean, reason text, expires_at timestamptz, license_id uuid)
language plpgsql security definer as $$
declare
  v_lic public.licenses%rowtype;
begin
  select * into v_lic from public.licenses where key_code = upper(trim(p_key));
  if not found then return query select false, 'invalid'::text, null::timestamptz, null::uuid; return; end if;
  if v_lic.status = 'revoked' then return query select false, 'revoked'::text, v_lic.expires_at, v_lic.id; return; end if;
  if v_lic.expires_at is not null and v_lic.expires_at < now() then
    return query select false, 'expired'::text, v_lic.expires_at, v_lic.id; return;
  end if;
  if not exists (select 1 from public.devices where license_id = v_lic.id and hwid = p_hwid) then
    return query select false, 'not_bound'::text, v_lic.expires_at, v_lic.id; return;
  end if;
  return query select true, 'ok'::text, v_lic.expires_at, v_lic.id;
end;
$$;
