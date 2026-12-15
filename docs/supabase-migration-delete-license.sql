-- Outlook AM — License System: migration 4 (2026-12-15, dashboard delete)
-- Run in Supabase Dashboard → SQL Editor (same place as schema + migrations 1-3).
-- Independent of migration 3 (deactivate_license) — order does not matter.
-- WHY: dashboard par revoked keys hamesha list mein rehti hain. Shoaib ko
-- option chahiye ke jo key remove/revoke kar di hai, usay PERMANENT delete
-- bhi kar sakay — server (Supabase) se bhi, sirf dashboard se chhupana nahi.
-- GUARD: jo key abhi ACTIVE hai (status 'active' aur expiry nahi guzri),
-- wo delete NAHI hogi — pehle Revoke karo, phir Delete. Expired key
-- (expiry guzar chuki) delete ho sakti hai.
-- Delete ke saath us key ke devices aur usage_daily rows bhi delete hote
-- hain (devices par wese bhi ON DELETE CASCADE hai; usage_daily par
-- ON DELETE SET NULL hai, is liye yahan explicit delete hai taake key ki
-- history bhi saaf ho jaye). installs rows nahi chherti — wo install ki
-- hain, key ki nahi.
-- Safe to re-run (DROP + CREATE). Return shape: one row (ok, reason):
--   (true,  'deleted')      — key + devices + usage rows delete ho gaye
--   (false, 'not_found')    — is id ki koi key nahi (pehle hi delete ho chuki?)
--   (false, 'still_active') — key abhi active hai; pehle Revoke karo
-- GRANT: sirf authenticated (dashboard login) ko. Anon/public ko NAHI —
-- delete_license app kabhi call nahi karta, sirf dashboard karta hai, aur
-- dashboard Supabase Auth login se chalta hai. Anon ko grant dene se
-- publishable key rakhne wala koi bhi shakhs revoked key delete kar sakta.
-- NOTE: qualify license_id as public.devices.license_id /
-- public.usage_daily.license_id inside the body (migration 2 lesson —
-- Postgres 42702 ambiguous column jab OUT column aur table column ka
-- naam aik ho; yahan OUT columns ok/reason hain, phir bhi qualify kiya hai).

drop function if exists public.delete_license(uuid);

create or replace function public.delete_license(p_license_id uuid)
returns table (ok boolean, reason text)
language plpgsql security definer as $$
declare
  v_lic public.licenses%rowtype;
begin
  select * into v_lic from public.licenses where id = p_license_id;
  if not found then
    return query select false, 'not_found'::text; return;
  end if;

  -- Guard: active (aur expiry na guzri hui) key delete nahi hogi.
  if v_lic.status = 'active'
     and (v_lic.expires_at is null or v_lic.expires_at >= now()) then
    return query select false, 'still_active'::text; return;
  end if;

  delete from public.usage_daily where public.usage_daily.license_id = v_lic.id;
  delete from public.devices where public.devices.license_id = v_lic.id;
  delete from public.licenses where id = v_lic.id;

  return query select true, 'deleted'::text;
end;
$$;

revoke execute on function public.delete_license(uuid) from public;
revoke execute on function public.delete_license(uuid) from anon;
grant execute on function public.delete_license(uuid) to authenticated;
