<div dir="rtl">

# المنصات والتثبيت

بدءًا من الإصدار التالي لـ [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14)، سيتوفر مثبّت Windows x64 فقط. نزّل ملف `.exe` الذي يحتوي اسمه على `windows-x64-setup`. عند الترقية من إصدار قديم، ثبّت التحديث الأول يدويًا.

قبل التشغيل، قارن قيمة SHA-256 بالقيمة الواردة في ملاحظات الإصدار. للإصدار 0.0.6+14 استخدم ملف `.sha256` المطابق. تعني كلمة `unsigned` في الاسم أن المثبّت غير موقّع.

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

تُحفظ البيانات افتراضيًا في `%LOCALAPPDATA%\Zeta`. انسخ مجلد `data` احتياطيًا قبل الانتقال من النسخة المحمولة.

[سياسة توقيع الشيفرة](../../../CODE_SIGNING.md)

</div>
