-- Outlook AM — License System: migration 3 (2026-12-02, v0.50 item 3)
-- Run in Supabase Dashboard → SQL Editor (same place as schema + migrations 1-2).
-- WHY: a user who reinstalls Windows gets a NEW hardware id. The OLD
-- device row stays bound to the key, so the 1-device limit stays used
-- up and re-activation on the fresh install fails with
-- "limit_reached". This RPC lets the user deactivate the key on THIS
-- device BEFORE reinstalling, freeing the slot. The app wipes its
-- local cached activation ONLY after the server confirms the delete —
-- server unreachable / RPC missing means nothing changes locally
-- (the app shows the real failure and keeps key + device as-is).
-- Safe to re-run (DROP + CREATE). Return shape: one row (ok, reason).
-- NOTE: qualify license_id as public.devices.license_id inside the
-- body (migration 2 lesson — Postgres 42702 "column reference
-- license_id is ambiguous" when the OUT column and the table column
-- share the name).

drop function if exists public.deactivate_license(text, text);

create or replace function public.deactivate_license(p_key text, p_hwid text)
returns table (ok boolean, reason text)
language plpgsql security definer as $$
declare
  v_lic public.licenses%rowtype;
begin
  select * into v_lic from public.licenses where key_code = upper(trim(p_key));
  if not found then
    return query select false, 'invalid'::text; return;
  end if;
  if v_lic.status = 'revoked' then
    return query select false, 'revoked'::text; return;
  end if;
  if v_lic.expires_at is not null and v_lic.expires_at < now() then
    return query select false, 'expired'::text; return;
  end if;

  delete from public.devices where public.devices.license_id = v_lic.id and hwid = p_hwid;
  if not found then
    return query select false, 'not_bound'::text; return;
  end if;

  return query select true, 'ok'::text;
end;
$$;
