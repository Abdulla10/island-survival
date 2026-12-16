# دليل تثبيت خادم اللعبة

الخادم يعمل داخل Docker على أي سيرفر Linux (مثل سيرفر Hostinger VPS)، ومعه قاعدة البيانات PostgreSQL والتخزين المؤقت Redis ونسخة احتياطية يومية.

## المتطلبات

- سيرفر Linux فيه Docker وDocker Compose.
- نطاق فرعي للعبة، مثل `api.اسم-نطاقك.com`، يشير إلى عنوان السيرفر.

## خطوات التثبيت

```bash
git clone https://github.com/Abdulla10/island-survival.git
cd island-survival
cp .env.example .env
nano .env          # ضع قيمتين طويلتين عشوائيتين لكلمة مرور قاعدة البيانات والسر
docker compose up -d --build
curl http://127.0.0.1:8080/health
```

إذا ظهر `{"status":"ok"}` فالخادم يعمل.

## HTTPS

الخادم يستمع على `127.0.0.1:8080` فقط. ضع أمامه Caddy أو Nginx بشهادة HTTPS. مثال Caddy:

```
api.example.com {
    reverse_proxy 127.0.0.1:8080
}
```

## الأمان

- كلمات المرور تُخزن مشفرة بـ PBKDF2-SHA256.
- رموز الجلسات تُخزن على شكل بصمة SHA-256 فقط.
- كلمة مرور قاعدة البيانات والأسرار موجودة في ملف `.env` على السيرفر، وليست داخل التطبيق.
- النسخ الاحتياطية اليومية تُحفظ في مجلد `backups/` لمدة 14 يوماً.

## واجهة الخادم (API)

| الطلب | الوظيفة |
|---|---|
| `POST /api/auth/register` | إنشاء حساب |
| `POST /api/auth/login` | تسجيل الدخول |
| `POST /api/auth/logout` | تسجيل الخروج |
| `GET /api/me/state` | حالة المستوطنة، بعد احتساب التقدم منذ آخر دخول |
| `POST /api/settlement/build` | بناء مبنى جديد |
| `POST /api/settlement/upgrade` | تطوير مبنى |
| `POST /api/settlement/cancel` | إلغاء بناء |
| `POST /api/settlement/repair` | إصلاح مبنى متضرر |
| `POST /api/settlement/move` | نقل مبنى |
| `POST /api/troops/train` | تدريب قوات |
| `POST /api/battle/pve` | مهاجمة وكر وحوش |
| `POST /api/battle/pvp` | مهاجمة لاعب حقيقي |
| `GET /api/battle/{id}` | تقرير معركة |
| `GET /api/leaderboard` | ترتيب اللاعبين |
| `GET /api/catalog` | بيانات المباني والأبطال والموارد |

كل طلب يغيّر الحالة يقبل ترويسة `Idempotency-Key`. تكرار الطلب بالمفتاح نفسه يعيد النتيجة الأولى، ولا يخصم الموارد مرتين.
