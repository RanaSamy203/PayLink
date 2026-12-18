# Part B – Billers (HANDOFF)

## الدمج بدون تعارض
الموديول ده في فولدرين جداد بس: `src/PayLink.Billers` و `tests/PayLink.Billers.Tests`. مفيش حاجة بتتعدل في ملفات حد تاني.

```bash
git checkout -b feature/part-b-billers
# انسخ الفولدرين جوه الريبو
dotnet sln add src/PayLink.Billers tests/PayLink.Billers.Tests
dotnet test tests/PayLink.Billers.Tests
```
- لو الـ SDK عندكم مش net8.0، غيّر `TargetFramework` في الـ csproj الاتنين (ونسخ الباكدجات لو لزم).
- في `Program.cs` (الـ API): `builder.Services.AddPayLinkBillers(builder.Configuration);`
- انسخ `appsettings.billers.sample.json` جوه الـ appsettings (قسم `Billers`) و `CallbackSecret`/`SigningKey` يتحطوا في env مش في git.

## اللي لازم يعمله Part A (Payment core)
1. يسجّل `IBillerOutcomeSink` (بيتنادى لما TopUpNet/NetCo يردوا بعدين) ويحوّل النتيجة لـ Completed/Failed.
2. ينادي `IBillerAdapterFactory.Create(code)` وبعدين `PayAsync` / `QueryStatusAsync`.
3. التعامل مع `BillerPaymentStatus`:
   - `Confirmed` -> Completed | `Refused` -> Failed | `Unknown` -> Unknown (مفيش refund تلقائي، الـ retries 1/5/15 دقيقة).
   - `Accepted` (TopUpNet/NetCo) -> يفضل SentToBiller لحد الـ callback.
4. قبل الـ inquiry يشيك على `adapter.SupportsLiveInquiry`؛ لو false (TopUpNet, NetCo) يستخدم المبلغ اللي العميل دخله.
5. Controller للـ callback: `POST api/callbacks/topupnet` يقرا الـ raw body + header `X-Signature` وينادي `TopUpNetCallbackHandler.HandleAsync(rawBody, signature)` (يرجّع 200 لو Processed أو DuplicateIgnored، و 401 لو InvalidSignature، و 400 لو Malformed).
6. Job يومي لـ NetCo: `BuildBatchCsv()` يبعتها، ولما يوصل ملف النتيجة `ApplyResultFileAsync(csv)`.

## افتراضات لازم تتأكد منها مع الـ mock servers
الـ brief مفيهوش أسماء الحقول بالظبط، فأنا افترضتها (متعلّمة بـ `NOTE` في الكود):
- ElectroCo v1: `meterNumber`, `amount`, `reference` / رد `status: paid|refused`.
- ElectroCo v2: `meter_no`, `amount_piasters`, `request_id`, هيدر `X-Signature` = HMAC-SHA256 hex.
- AquaCo: عناصر XML `GetBill/PayBill/QueryPayment` وأكواد 0/101/102/103/199.
- TopUpNet: `phone`, `amount`, `reference`, `callbackUrl` / callback بـ `reference,status,errorCode,message` وهيدر `X-Signature`.
لو الـ contract عندكم مختلف، التعديل في ملف البروتوكول/الـ adapter بتاعه بس.

## الـ Hard cases وتغطيتها
- #2 ElectroCo 12s -> `Slow_biller_gives_Unknown`
- #3 AquaCo error -> `Error_code_gives_Refused_with_clear_reason`
- #6 callback مرتين -> `Duplicate_callback_is_processed_once`
- #8 biller جديد -> `New_biller_works_without_changing_existing_code`
- ElectroCo v2 (change request) -> `V2_sends_piasters_and_valid_signature`

## الأنماط
Adapter (كل biller) + Factory (`BillerAdapterFactory`) + Strategy داخلي (`IElectroCoProtocol` v1/v2).
