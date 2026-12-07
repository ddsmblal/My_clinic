// خادم عدّاد مستخدمي برنامج العيادة — Cloudflare Worker + D1
//
// POST /v1/ping   يرسله البرنامج مرة يومياً: رقم الجهاز العشوائي + الإصدار + اللغة
//                 (+ الاسم والمدينة فقط إذا اختار الطبيب إظهار اسمه). يرد بالإحصاءات.
// GET  /v1/stats  عدد الأطباء النشطين وقائمة الأسماء المعتمدة.
// GET  /admin     صفحة مراجعة الأسماء (بكلمة السر ADMIN_KEY).
//
// لا يُحفظ عنوان IP ولا أي بيانات مرضى.

const ACTIVE_DAYS = 30;          // الطبيب "نشط" إذا شغّل البرنامج خلال آخر 30 يوماً
const NAME_ACTIVE_DAYS = 90;     // الاسم يبقى في القائمة 90 يوماً بعد آخر تشغيل
const MAX_NAME = 60;
const MAX_CITY = 40;
const DAY_MS = 24 * 60 * 60 * 1000;

const JSON_HEADERS = { "content-type": "application/json; charset=utf-8" };

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    try {
      if (url.pathname === "/v1/ping" && request.method === "POST") return await ping(request, env);
      if (url.pathname === "/v1/stats" && request.method === "GET") return json(await stats(env), 200, 600);
      if (url.pathname === "/admin" && request.method === "GET") return adminPage();
      if (url.pathname === "/v1/admin/names" && request.method === "GET") return await adminNames(request, env);
      if (url.pathname === "/v1/admin/review" && request.method === "POST") return await adminReview(request, env);
      return json({ error: "not_found" }, 404);
    } catch (err) {
      return json({ error: "server_error" }, 500);
    }
  },
};

function json(body, status = 200, maxAge = 0) {
  const headers = { ...JSON_HEADERS };
  headers["cache-control"] = maxAge > 0 ? `public, max-age=${maxAge}` : "no-store";
  return new Response(JSON.stringify(body), { status, headers });
}

/** رقم هاتف/واتساب: أرقام فقط مع رمز الدولة (7 إلى 15 رقماً)، أو null */
function cleanPhone(value) {
  if (typeof value !== "string") return null;
  const raw = value.replace(/[^\d+]/g, "");
  // رقم محلي (يبدأ بصفر واحد مثل 0999...) لا يصلح لرابط واتساب: نطلب رمز الدولة
  if (/^0[1-9]/.test(raw)) return null;
  const digits = raw.replace(/[^\d]/g, "").replace(/^00/, "");
  return digits.length >= 7 && digits.length <= 15 ? digits : null;
}

/**
 * صفحة فيسبوك: تُقبل روابط facebook.com / fb.com أو اسم الصفحة وحده،
 * وتُحفظ دائماً بصيغة https://www.facebook.com/... (لا روابط لمواقع أخرى)
 */
function cleanFacebook(value) {
  if (typeof value !== "string") return null;
  let text = value.trim();
  if (!text) return null;
  if (!/^https?:\/\//i.test(text) && !/^(www\.|m\.)?(facebook\.com|fb\.com)\//i.test(text)) {
    text = "https://www.facebook.com/" + text.replace(/^@/, "");
  } else if (!/^https?:\/\//i.test(text)) {
    text = "https://" + text;
  }
  let url;
  try { url = new URL(text); } catch { return null; }
  const host = url.hostname.toLowerCase();
  if (!["facebook.com", "www.facebook.com", "m.facebook.com", "fb.com", "www.fb.com", "web.facebook.com"].includes(host)) return null;
  const path = url.pathname.replace(/\/+$/, "");
  if (!path || path === "/" || !/^[\/\w.\-%]+$/.test(path)) return null;
  const query = url.pathname.startsWith("/profile.php") && /^\d+$/.test(url.searchParams.get("id") ?? "")
    ? "?id=" + url.searchParams.get("id") : "";
  const full = "https://www.facebook.com" + path + query;
  return full.length <= 200 ? full : null;
}

/** نص قصير نظيف: بلا محارف تحكم أو وسوم، وبطول محدود */
function clean(value, max) {
  if (typeof value !== "string") return null;
  const text = value.replace(/[\u0000-\u001F\u007F<>]/g, "").replace(/\s+/g, " ").trim();
  return text ? text.slice(0, max) : null;
}

async function ping(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "bad_json" }, 400);
  }

  const id = typeof body.id === "string" ? body.id.toLowerCase() : "";
  if (!/^[0-9a-f]{32}$/.test(id)) return json({ error: "bad_id" }, 400);

  const version = clean(body.version, 20);
  const lang = clean(body.lang, 5);
  const showName = body.showName === true;
  const name = showName ? clean(body.name, MAX_NAME) : null;
  const city = showName ? clean(body.city, MAX_CITY) : null;
  const phone = showName ? cleanPhone(body.phone) : null;
  const facebook = showName ? cleanFacebook(body.facebook) : null;
  const now = Date.now();

  const existing = await env.DB.prepare("SELECT name, city, phone, facebook, show_name, name_status FROM devices WHERE id = ?")
    .bind(id).first();

  // تغيّر الاسم أو المدينة أو الهاتف أو فيسبوك، أو أُظهر الاسم من جديد ← يعود للمراجعة.
  // إخفاء الاسم يحذفه مع كل بيانات التواصل من الخادم.
  let nameStatus = "none";
  if (showName && name) {
    const unchanged = existing && existing.show_name === 1 && existing.name === name && existing.city === city
      && existing.phone === phone && existing.facebook === facebook;
    nameStatus = unchanged ? existing.name_status : "pending";
  }

  if (existing) {
    await env.DB.prepare(
      "UPDATE devices SET last_seen = ?, version = ?, lang = ?, name = ?, city = ?, phone = ?, facebook = ?, show_name = ?, name_status = ? WHERE id = ?"
    ).bind(now, version, lang, name, city, phone, facebook, showName && name ? 1 : 0, nameStatus, id).run();
  } else {
    await env.DB.prepare(
      "INSERT INTO devices (id, first_seen, last_seen, version, lang, name, city, phone, facebook, show_name, name_status) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)"
    ).bind(id, now, now, version, lang, name, city, phone, facebook, showName && name ? 1 : 0, nameStatus).run();
  }

  // يعيد للبرنامج ما حُفظ فعلاً، ليعرف الطبيب إن رُفض رقم أو رابط غير صالح
  return json({ ...(await stats(env)), me: { nameStatus, phoneSaved: !!phone, facebookSaved: !!facebook } });
}

async function stats(env) {
  const now = Date.now();
  const active = await env.DB.prepare("SELECT COUNT(*) AS n FROM devices WHERE last_seen >= ?")
    .bind(now - ACTIVE_DAYS * DAY_MS).first();
  const names = await env.DB.prepare(
    "SELECT name, city, phone, facebook FROM devices WHERE show_name = 1 AND name_status = 'approved' AND last_seen >= ? ORDER BY name LIMIT 500"
  ).bind(now - NAME_ACTIVE_DAYS * DAY_MS).all();
  return {
    doctors: active?.n ?? 0,
    names: (names.results ?? []).map((r) => ({ name: r.name, city: r.city, phone: r.phone, facebook: r.facebook })),
  };
}

// ===== مراجعة الأسماء =====

function constantTimeEqual(a, b) {
  if (typeof a !== "string" || typeof b !== "string" || a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

function isAdmin(request, env) {
  return !!env.ADMIN_KEY && constantTimeEqual(request.headers.get("x-admin-key") ?? "", env.ADMIN_KEY);
}

async function adminNames(request, env) {
  if (!isAdmin(request, env)) return json({ error: "unauthorized" }, 401);
  const rows = await env.DB.prepare(
    "SELECT id, name, city, phone, facebook, name_status, last_seen FROM devices WHERE show_name = 1 ORDER BY CASE name_status WHEN 'pending' THEN 0 ELSE 1 END, last_seen DESC LIMIT 500"
  ).all();
  const totals = await env.DB.prepare("SELECT COUNT(*) AS total FROM devices").first();
  // stats أولاً: قائمته العامة (المعتمدون فقط) لا يجب أن تغطي قائمة المراجعة الكاملة
  return json({ ...(await stats(env)), names: rows.results ?? [], totalDevices: totals?.total ?? 0 });
}

async function adminReview(request, env) {
  if (!isAdmin(request, env)) return json({ error: "unauthorized" }, 401);
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "bad_json" }, 400);
  }
  if (!/^[0-9a-f]{32}$/.test(body.id ?? "") || !["approved", "rejected", "pending"].includes(body.status)) {
    return json({ error: "bad_request" }, 400);
  }
  await env.DB.prepare("UPDATE devices SET name_status = ? WHERE id = ? AND show_name = 1")
    .bind(body.status, body.id).run();
  return json({ ok: true });
}

function adminPage() {
  const html = `<!DOCTYPE html>
<html lang="ar" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex"><title>مراجعة أسماء الأطباء</title>
<style>
body{font-family:Segoe UI,Tahoma,sans-serif;background:#F8FAFB;color:#1F2937;margin:0;padding:24px}
h1{font-size:22px;color:#1E3A8A;margin:0 0 12px}
.card{background:#fff;border:1px solid #E5E7EB;border-radius:10px;padding:16px;margin-bottom:16px}
table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #E5E7EB;padding:8px;text-align:right}
th{background:#EFF6FF}button{padding:5px 12px;border-radius:6px;border:1px solid #CBD5E1;background:#fff;cursor:pointer;margin-left:4px}
.ok{background:#059669;color:#fff;border-color:#059669}.no{background:#DC2626;color:#fff;border-color:#DC2626}
.pending{color:#B45309;font-weight:600}.approved{color:#047857}.rejected{color:#B91C1C}
input{padding:6px 10px;border:1px solid #CBD5E1;border-radius:6px;width:260px}
</style></head><body>
<h1>مراجعة أسماء الأطباء</h1>
<div class="card" id="login"><input id="key" type="password" placeholder="كلمة السر"> <button class="ok" onclick="login()">دخول</button> <span id="err"></span></div>
<div class="card" id="summary" hidden></div>
<div class="card" id="list" hidden></div>
<script>
const statusText={pending:"بانتظار المراجعة",approved:"معتمد",rejected:"مرفوض"};
function key(){return sessionStorage.getItem("k")||""}
function login(){sessionStorage.setItem("k",document.getElementById("key").value);load()}
function esc(s){return String(s??"").replace(/[&<>"]/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]))}
async function load(){
  const r=await fetch("/v1/admin/names",{headers:{"x-admin-key":key()}});
  if(r.status===401){document.getElementById("err").textContent="كلمة السر غير صحيحة";return}
  const d=await r.json();
  document.getElementById("login").hidden=true;
  const s=document.getElementById("summary");s.hidden=false;
  s.innerHTML="الأطباء النشطون (آخر 30 يوماً): <b>"+d.doctors+"</b> &nbsp;·&nbsp; كل الأجهزة منذ البداية: <b>"+d.totalDevices+"</b> &nbsp;·&nbsp; أسماء ظاهرة: <b>"+d.names.filter(n=>n.name_status==="approved").length+"</b>";
  const rows=d.names.map(n=>"<tr><td>"+esc(n.name)+"</td><td>"+esc(n.city)+"</td><td dir='ltr'>"+(n.phone?"+"+esc(n.phone):"")+"</td><td>"+(n.facebook?"<a href='"+esc(n.facebook)+"' target='_blank' rel='noopener noreferrer'>فتح</a>":"")+"</td><td class='"+n.name_status+"'>"+(statusText[n.name_status]||n.name_status)+"</td><td>"+new Date(n.last_seen).toLocaleDateString("ar")+"</td><td><button class='ok' onclick=\\"review('"+n.id+"','approved')\\">قبول</button><button class='no' onclick=\\"review('"+n.id+"','rejected')\\">رفض</button></td></tr>").join("");
  const l=document.getElementById("list");l.hidden=false;
  l.innerHTML=d.names.length?"<table><tr><th>الاسم</th><th>المدينة</th><th>الهاتف</th><th>فيسبوك</th><th>الحالة</th><th>آخر تشغيل</th><th></th></tr>"+rows+"</table>":"لا توجد أسماء بعد.";
}
async function review(id,status){
  await fetch("/v1/admin/review",{method:"POST",headers:{"x-admin-key":key(),"content-type":"application/json"},body:JSON.stringify({id,status})});
  load();
}
if(key())load();
</script></body></html>`;
  return new Response(html, { headers: { "content-type": "text/html; charset=utf-8", "cache-control": "no-store" } });
}
