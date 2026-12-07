-- 2026-12-07: هاتف/واتساب وصفحة فيسبوك للأطباء الذين يُظهرون أسماءهم
-- (قاعدة أُنشئت قبل هذا التاريخ فقط؛ schema.sql فيه العمودان أصلاً)
--   npx wrangler d1 execute myclinic-community --remote --file migrations/001_contact.sql
ALTER TABLE devices ADD COLUMN phone TEXT;
ALTER TABLE devices ADD COLUMN facebook TEXT;
