-- عدّاد مستخدمي برنامج العيادة (Cloudflare D1)
-- جهاز واحد = صف واحد. لا يُحفظ عنوان IP ولا أي بيانات مرضى.
CREATE TABLE IF NOT EXISTS devices (
    id          TEXT PRIMARY KEY,          -- رقم عشوائي يُنشأ على الجهاز عند أول تشغيل
    first_seen  INTEGER NOT NULL,          -- unix ms
    last_seen   INTEGER NOT NULL,          -- unix ms
    version     TEXT,
    lang        TEXT,
    name        TEXT,                      -- يُحفظ فقط إذا اختار الطبيب إظهار اسمه
    city        TEXT,
    phone       TEXT,                      -- هاتف/واتساب بأرقام فقط مع رمز الدولة (اختياري، مع الاسم فقط)
    facebook    TEXT,                      -- رابط صفحة فيسبوك بصيغة https://www.facebook.com/... (اختياري)
    show_name   INTEGER NOT NULL DEFAULT 0,
    name_status TEXT NOT NULL DEFAULT 'none' -- none | pending | approved | rejected
);

CREATE INDEX IF NOT EXISTS idx_devices_last_seen ON devices(last_seen);
CREATE INDEX IF NOT EXISTS idx_devices_name_status ON devices(name_status);
