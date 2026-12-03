# PE-01.06 — Plugin/Capability Architecture Audit

- **PR:** #825 (merged)
- **Audit source snapshot:** branch `feature/pe-01-06-capability-dependency-ordering`, commit `5304d8e` (read-only historical snapshot)
- **Last recorded `develop` integration state:** commit `b8aba7d` (PR #825 merge at the time of the last report; not fully audited here)
- **Historical documentation baseline:** commit `c936c4334aa8b9277620374d5b34f0ac4ecca542` (Blueprint source only; not the audit source)
- **Date:** 2026-12-03
- **Task type:** Architecture audit (read-only) plus policy alignment update
- **Implementation code changed:** none

> دامنه: این Audit فقط بر اساس Source Snapshot مشخص‌شده در commit `5304d8e` انجام شده است. Commit `b8aba7d` صرفاً آخرین وضعیت Integration گزارش‌شده روی `develop` است و Audit کاملی از آن انجام نشده است. Commit `c936c433...` نیز Baseline تاریخی مستندات Blueprint است و مبنای این Audit نیست. بنابراین یافته‌های این سند تاریخی‌اند و بدون بررسی مجدد Repository نباید به‌عنوان وضعیت تأییدشدهٔ آخرین Commit یا HEAD فعلی `develop` تلقی شوند. این نسخه فقط برای شفاف‌سازی تاریخی و هماهنگ‌سازی با سیاست «جایگزینی مستقیم معماری قدیمی» به‌روزرسانی شده و هیچ کد محصول تغییر نکرده است.

## به‌روزرسانی سیاست — جایگزینی مستقیم، نه Deprecation

BitWrite Ocelot Console هنوز نسخهٔ رسمی منتشرشده ندارد و هیچ نصب عملیاتی یا مصرف‌کنندهٔ خارجی وجود ندارد که نیازمند Backward Compatibility با معماری قبلی Plugin باشد. بنابراین:

- معماری قدیمی Plugin به‌صورت مستقیم جایگزین می‌شود؛ نه Deprecate و نه Adapter.
- هیچ Adapter یا Compatibility Layer برای حفظ `IOcelotPlugin` و مدل‌های وابسته ایجاد نمی‌شود.
- داده‌های Legacy محیط توسعه می‌توانند پاک یا جایگزین شوند؛ تبدیل سازگار داده لازم نیست.
- API، DTO، Persistence Model، UI، Sampleها و تست‌ها بدون رعایت سازگاری با طراحی قبلی بازنویسی می‌شوند.
- Snapshot و Publication همچنان Plugin-aware می‌مانند؛ فقط وابستگی آن‌ها به مدل و قرارداد قدیمی Plugin حذف می‌شود.

هر عبارت «Deprecate/rename»، «Migration/Backward Compatibility» یا «Handle legacy metadata» در ادامهٔ این سند باید در همین چارچوب خوانده شود.

## ۱. نتیجه کلی

معماری هدف در **لایه قراردادهای عمومی** پیشرفت واقعی داشته است: مدل Manifest، Capability مستقل، تفکیک Host/Configuration/Execution، گراف وابستگی و ترتیب، و Contextهای کنترل‌شده Runtime ساخته شده‌اند. اما این مدل هنوز **در مسیر تولید و اجرا فعال نیست**:

- Control Plane هنوز از مدل قدیمی `IOcelotPlugin` و `Domain.Plugins.PluginManifest` استفاده می‌کند.
- Gateway Runtime هیچ Host واقعی برای `IRuntimePlugin`/`IRuntimeCapability` ندارد.
- `CapabilityDependencyValidator` و `PluginManifestValidator` در تولید فراخوانی نمی‌شوند.
- Snapshot و Publication هنوز Plugin-aware نیستند.
- سناریوی مرجع Consumer Context → Rate Limiting با قراردادهای فعلی قابل پیاده‌سازی نیست.

به بیان دقیق: **مدل هدف ساخته شده، اما سیستم هدف ساخته نشده است.**

---

## ۲. نقشه وضعیت فعلی

| لایه | شواهد | مسئولیت واقعی | استفاده در تولید |
|---|---|---|---|
| `Plugin.Abstractions` | `PluginManifest`, `PluginCapabilityDescriptor`, `CapabilityDependencyValidator` | قرارداد عمومی Manifest/Capability و اعتبارسنجی | فقط تست و Sample |
| `Plugin.Configuration` | `IConfigurationPlugin`, `IConfigurationCapability` | قرارداد Configuration Capability | فقط تست و Sample |
| `Gateway.Abstractions` | `IRuntimePlugin`, `IRuntimeCapability`, `IRuntimePluginCatalog` | قرارداد Runtime Capability | فقط تست و Sample |
| Domain/Infrastructure قدیمی | `IOcelotPlugin`, `Domain.Plugins.PluginManifest`, `PluginCapability` | مدل فعلی Plugin در Control Plane | بله، مسیر اصلی |
| `RuntimeAdapter` | `RuntimeAdapter.cs` | دریافت Snapshot و اعمال Ocelot config | بله، بدون Runtime Plugin Host |
| Gateway nodes | `nodes/ocelot.gateway.node-*` | Ocelot + Redis | بدون ارجاع به بسته‌های جدید |
| Snapshot | `Snapshot.cs`, `CreateSnapshotCommandHandler.cs` | فقط Ocelot JSON + hash | بدون Plugin lock/extension manifest |

---

## ۳. مسئولیت واقعی اجزای کلیدی

### ۳.۱ مدل جدید Capability

- `PluginManifest` فقط **متادیتای اعلانی** است: شناسه، نسخه، Publisher، Compatibility، Capabilities، Dependencies و Deprecation.
  `src/BitWrite.OcelotConsole.Plugin.Abstractions/PluginManifest.cs:19-95`
- `PluginCapabilityDescriptor` فقط **توصیف Capability** است: ID، نوع، Host، نسخه قرارداد، نیاز به Configuration، Scopeها، ExecutionScope، Dependencies و Ordering.
  `src/BitWrite.OcelotConsole.Plugin.Abstractions/PluginCapabilityDescriptor.cs:19-91`
- `CapabilityType`، `PluginHost`، `ConfigurationScope` و `ExecutionScope` مفاهیم مستقل‌اند و به‌درستی از هم جدا شده‌اند.
  `CapabilityType.cs:11-52`، `PluginHost.cs:11-33`، `ConfigurationScope.cs:11-37`، `ExecutionScope.cs:13-40`

این بخش با تعریف هدف «Capability مستقل با قرارداد، مسئولیت و مرز مشخص» هم‌راستاست، اما فقط **توصیف** است و هیچ اجرایی ندارد.

### ۳.۲ اعتبارسنجی Manifest

`PluginManifestValidator` به‌صورت ساختاری و بدون throw کار می‌کند و شناسه، نسخه، Publisher، Compatibility، Capabilities، Dependencies و Deprecation را بررسی می‌کند.
`src/BitWrite.OcelotConsole.Plugin.Abstractions/PluginManifestValidator.cs:21-75`

اعتبارسنجی Capability شامل نوع، Host، نسخه قرارداد، ConfigurationRequirement، Scopeها، ExecutionScope، ترکیب Host/Type، Dependencies و Ordering است.
`PluginManifestValidator.cs:349-460`

این طراحی با هدف «تشخیص‌های ساختاریافته و قابل اقدام» مطابق است، اما در تولید فراخوانی نمی‌شود.

### ۳.۳ گراف وابستگی و ترتیب

`CapabilityDependencyValidator` یک گراف از Capabilityها می‌سازد، وابستگی‌ها و Ordering را به یال تبدیل می‌کند، provider گمشده/نسخه ناسازگار/تکرار/چرخه را تشخیص می‌دهد و ترتیب قطعی برمی‌گرداند.
`src/BitWrite.OcelotConsole.Plugin.Abstractions/CapabilityDependencyValidator.cs:27-109`
`CapabilityDependencyValidator.cs:171-247`
`CapabilityDependencyValidator.cs:249-335`
`CapabilityDependencyValidator.cs:337-460`

این بخش از نظر الگوریتمی یکی از کامل‌ترین قسمت‌های پیاده‌سازی است، اما **هیچ Host یا Snapshot/Publication از آن استفاده نمی‌کند**.

### ۳.۴ قراردادهای Configuration

`IConfigurationPlugin` و `IConfigurationCapability` قرارداد عمومی Control Plane هستند.
`src/BitWrite.OcelotConsole.Plugin.Configuration/IConfigurationPlugin.cs:13-24`
`src/BitWrite.OcelotConsole.Plugin.Configuration/IConfigurationCapability.cs:20-43`

`ConfigurationContributionContext` و `ConfigurationDocument` نیز Context و payload کنترل‌شده می‌دهند.
`ConfigurationContributionContext.cs:12-63`
`ConfigurationDocument.cs:14-84`

اما تولید همچنان از `IOcelotPlugin.ConfigureRoute` استفاده می‌کند، نه `IConfigurationCapability.ContributeAsync`.

### ۳.۵ قراردادهای Runtime

`IRuntimePlugin` و `IRuntimeCapability` قرارداد عمومی Runtime هستند.
`src/BitWrite.OcelotConsole.Gateway.Abstractions/IRuntimePlugin.cs:14-25`
`src/BitWrite.OcelotConsole.Gateway.Abstractions/IRuntimeCapability.cs:19-35`

`IRuntimePluginCatalog`، `IRuntimeServiceRegistry`، `IRuntimeExtensionRegistry` و `IRuntimeDiagnostics` سطوح کنترل‌شده‌ای برای Catalog، سرویس‌ها، Extension Pointها و تشخیص‌ها هستند.
`IRuntimePluginCatalog.cs:13-39`
`IRuntimeServiceRegistry.cs:11-18`
`IRuntimeExtensionRegistry.cs:10-29`
`IRuntimeDiagnostics.cs:12-24`

اما هیچ implementation تولیدی از این قراردادها وجود ندارد.

### ۳.۶ مدل قدیمی

مدل فعلی Control Plane:

- `IOcelotPlugin` با `Manifest` و `ConfigureRoute`.
  `src/BitWrite.OcelotConsole.Domain/Plugins/IOcelotPlugin.cs:17-28`
- `Domain.Plugins.PluginManifest` با `Capabilities` از نوع `IReadOnlyList<string>`.
  `src/BitWrite.OcelotConsole.Domain/Plugins/PluginManifest.cs:28-36`
- `PluginCapability` با `Scope = CapabilityScope.Route`.
  `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs:256-261`
- `OcelotCapabilityResolver` که در واقع Catalog ویژگی‌های Ocelot است، نه Plugin Capability.
  `src/BitWrite.OcelotConsole.Domain/Services/OcelotCapabilityResolver.cs:10-17`
  `OcelotCapabilityResolver.cs:74-104`
  `OcelotCapabilityResolver.cs:107-128`

این مدل هنوز در `Api/Program.cs:81-93`، `ConfigurationBuilder.cs:234-258` و `RuntimeAdapter.cs:203-208, 233, 265-280` استفاده می‌شود.

---

## ۴. طبقه‌بندی یافته‌ها

### ۴.۱ مطابق معماری هدف

1. **جداسازی بسته‌های عمومی**
   `Plugin.Abstractions` هیچ PackageReference خارجی ندارد؛ `Plugin.Configuration` و `Gateway.Abstractions` فقط به `Plugin.Abstractions` ارجاع می‌دهند. این با ADR-0001 و مرزهای بسته‌بندی مطابق است.

2. **مدل Manifest و Capability مستقل**
   شناسه، نسخه، Publisher، Compatibility، Capabilities، Dependencies و Deprecation در Manifest وجود دارد و Capabilityها مستقل توصیف می‌شوند.
   `PluginManifest.cs:19-95`، `PluginCapabilityDescriptor.cs:19-91`

3. **پشتیبانی از چند Capability در یک Plugin**
   `IRuntimePlugin.RuntimeCapabilities` و `IConfigurationPlugin.ConfigurationCapabilities` لیستی هستند و Sample Runtime دو Capability دارد.
   `IRuntimePlugin.cs:21-24`، `IConfigurationPlugin.cs:20-23`، `samples/ThirdParty.RuntimePlugin/SampleRuntimePlugin.cs:22-48`

4. **تفکیک Host / Configuration Scope / Execution Scope / Capability Type**
   این مفاهیم enumهای جداگانه دارند و Validator ترکیب‌های نامعتبر را رد می‌کند.
   `PluginHost.cs:11-33`، `ConfigurationScope.cs:11-37`، `ExecutionScope.cs:13-40`، `CapabilityType.cs:11-52`

5. **اعتبارسنجی ساختاریافته Manifest**
   خطاها به‌صورت `PluginDiagnostic` با Stage و Path برمی‌گردند و Validation برای ورودی نامعتبر throw نمی‌کند.
   `PluginManifestValidator.cs:21-75`

6. **گراف وابستگی و ترتیب قطعی**
   Duplicate، Missing، Version Mismatch، Self Dependency و Cycle تشخیص داده می‌شود و ترتیب مستقل از ترتیب فایل‌سیستم است.
   `CapabilityDependencyValidator.cs:27-109`، `CapabilityDependencyValidator.cs:337-460`

7. **Contextهای کنترل‌شده Runtime**
   `RuntimeCapabilityRegistrationContext` عمداً Ocelot/ASP.NET Core/DI/Control Plane Domain را افشا نمی‌کند.
   `RuntimeCapabilityRegistrationContext.cs:12-94`

8. **قراردادهای Extension بدون وابستگی به Ocelot**
   `RuntimeMiddlewareRegistration`، `RuntimeDelegatingHandlerRegistration` و `RuntimeAuthenticationSchemeRegistration` فقط از BCL استفاده می‌کنند و Ocelot را به لایه Adapter موکول می‌کنند.
   `RuntimeMiddlewareRegistration.cs:12-61`، `RuntimeDelegatingHandlerRegistration.cs:13-104`، `RuntimeAuthenticationSchemeRegistration.cs:11-72`

9. **Sampleهای عمومی**
   Sampleها از بسته‌های NuGet عمومی استفاده می‌کنند، نه Domain/Infrastructure.
   `samples/ThirdParty.RuntimePlugin/ThirdParty.RuntimePlugin.csproj`، `samples/ThirdParty.ConfigurationPlugin/ThirdParty.ConfigurationPlugin.csproj`

---

### ۴.۲ نیازمند اصلاح

1. **مسیر تولید به مدل جدید وصل نیست**
   Control Plane همچنان `PluginCatalog` و `IOcelotPlugin` قدیمی را ثبت می‌کند.
   `src/BitWrite.OcelotConsole.Api/Program.cs:81-93`
   `InstallPluginCommandHandler.cs:53-60`
   `ConfigurationBuilder.cs:234-258`
   این بزرگ‌ترین شکاف است: قراردادهای جدید در تولید Source of Truth نیستند.

2. **Runtime Host وجود ندارد**
   در `src`، `nodes` و `Plugins` هیچ پیاده‌سازی تولیدی از `IRuntimePlugin`، `IRuntimeCapability`، `IRuntimePluginCatalog`، `IRuntimeServiceRegistry`، `IRuntimeExtensionRegistry` یا `IRuntimeDiagnostics` وجود ندارد. تنها پیاده‌سازی‌ها در Sample و تست هستند.
   `samples/ThirdParty.RuntimePlugin/SampleRuntimePlugin.cs:7,51`

3. **Configuration Host وجود ندارد**
   هیچ مسیر تولیدی `IConfigurationPlugin` را Discovery نمی‌کند و `IConfigurationCapability.ContributeAsync` یا `GetSchema` را فراخوانی نمی‌کند.
   `IConfigurationCapability.cs:20-43`

4. **Dependency/Ordering Validator در تولید استفاده نمی‌شود**
   `CapabilityDependencyValidator.Validate` فقط در تست‌ها فراخوانی می‌شود. هیچ‌کدام از Discovery، Snapshot Validation، Publication Preflight یا Gateway Startup آن را صدا نمی‌زنند.
   `CapabilityDependencyValidator.cs:27`

5. **Snapshot و Publication هنوز Plugin-aware نیستند**
   `Snapshot` فقط `Content`، `Hash` و ValidationResults را نگه می‌دارد.
   `src/BitWrite.OcelotConsole.Domain/Aggregates/Snapshot/Snapshot.cs:18-28`
   `CreateSnapshotCommandHandler.cs:150-164, 198-217`
   هیچ `bitwrite.extensions.json`، Plugin lock، Capability lock، package digest یا Runtime inventory در Snapshot وجود ندارد.

6. **Gateway Integration Package وجود ندارد**
   بسته `BitWrite.OcelotConsole.Gateway.Ocelot` در `src` ساخته نشده است. Nodeهای Gateway فقط Ocelot و Redis را ارجاع می‌دهند.
   `nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj:28-30`
   بنابراین Composition واقعی Pipeline، Handler، Authentication و Lifecycle وجود ندارد.

7. **مدل قدیمی هنوز Capability را با مفهوم Ocelot/Route مخلوط می‌کند**
   `Domain.Plugins.PluginManifest.Capabilities` از نوع `IReadOnlyList<string>` است و `PluginCapability.Scope` به `CapabilityScope.Route` مقداردهی می‌شود.
   `Domain/Plugins/PluginManifest.cs:28-36`، `Domain/Aggregates/Plugin/Plugin.cs:256-261`
   `OcelotCapabilityResolver` نیز یک Catalog ویژگی‌های Ocelot است، نه Plugin Capability، اما در `RuntimeAdapter` به‌عنوان «Capability» گزارش می‌شود.
   `OcelotCapabilityResolver.cs:10-17`، `RuntimeAdapter.cs:265-280`

8. **ناسازگاری در Identity جستجوی Capability**
   `CapabilityId` رسماً «scoped به Plugin» است.
   `CapabilityId.cs:10-12`
   Validator نیز کلید داخلی را از `PluginId + CapabilityId` می‌سازد.
   `CapabilityDependencyValidator.cs:485-486`
   اما `IRuntimePluginCatalog.TryGetCapability` فقط `CapabilityId` می‌گیرد.
   `IRuntimePluginCatalog.cs:36-38`
   اگر دو Plugin همان CapabilityId را اعلام کنند، جستجو مبهم می‌شود. همچنین پیام `DuplicateCapabilityProvider` در `CapabilityDependencyValidator.cs:50-57` با این واقعیت هم‌خوان نیست.

9. **Manifest فاقد متادیتای Schema/Default Configuration است**
   `PluginManifest` هیچ `configurationSchemas[]` یا `defaultConfigurations[]` ندارد.
   `PluginManifest.cs:81-94`
   Schema و Default فقط از طریق `IConfigurationCapability.GetSchema` و `ConfigurationSchema` در زمان اجرا برگردانده می‌شوند.
   `ConfigurationSchema.cs:13-33`
   این با Blueprint §8 که Manifest را قرارداد اعلانی self-describing می‌خواهد، فاصله دارد.

10. **Type اعلام‌شده Capability در Runtime اجبار نمی‌شود**
    همه Runtime Capabilityها فقط `ConfigureAsync` دارند و می‌توانند هر نوع Extension را ثبت کنند.
    `IRuntimeCapability.cs:19-35`
    هیچ Hostای بررسی نمی‌کند که Capability با `Type = DelegatingHandler` واقعاً فقط DelegatingHandler ثبت کند، نه Middleware یا Authentication.

11. **Ordering فعلی Host/Type-aware نیست**
    `CapabilityDependencyValidator` همه Capabilityهای همه Manifestها را در یک گراف واحد وارد می‌کند و فیلتر Host/Type/PipelineStage ندارد.
    `CapabilityDependencyValidator.cs:112-169`
    برای Runtime Composition واقعی، Ordering باید حداقل per-host و per-extension-point باشد.

12. **وابستگی سطح Plugin Resolve نمی‌شود**
    `PluginManifestValidator` فقط صحت نحوی `PluginDependency` را بررسی می‌کند.
    `PluginManifestValidator.cs:976-1040`
    هیچ مرحله‌ای وجود ندارد که Pluginهای حاضر را Resolve کند، نسخه را تطبیق دهد یا وابستگی گمشده را در Snapshot/Publication/Gateway Startup رد کند.

13. **Sample قدیمی مرز عمومی SDK را نقض می‌کند**
    `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting` مستقیماً به Domain ارجاع می‌دهد.
    `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj:17`
    `RateLimitingPlugin.cs:16-29`
    این با الزام «Sampleها فقط از Packageهای عمومی استفاده کنند» ناسازگار است.

14. **سناریوی مرجع Consumer/Rate Limiting وجود ندارد**
    هیچ `ConsumerContext` یا قرارداد Request-scoped مشترک در `Gateway.Abstractions` نیست. Contextهای موجود فقط Registration/Lifecycle/Health هستند.
    `RuntimeCapabilityRegistrationContext.cs`، `RuntimeLifecycleContext.cs`، `RuntimeHealthContext.cs`
    بنابراین Consumer Resolution → Rate Limiting با قراردادهای فعلی قابل پیاده‌سازی نیست.

---

### ۴.۳ نیازمند تصمیم معماری

1. **سیاست Identity برای Capability**
   باید تصمیم گرفته شود که Capability ID **globally unique** است یا فقط در محدوده Plugin معنا دارد.
   - اگر scoped است: `IRuntimePluginCatalog` باید `(PluginId, CapabilityId)` بگیرد.
   - اگر global است: Manifest Validator باید Duplicate در سطح کل Composition را رد کند.
   این تصمیم روی Public API، Snapshot Lock و Runtime Inventory اثر مستقیم دارد.

2. **قرارداد Context مشترک Request-scoped**
   برای سناریوی Consumer، باید قرارداد نوع‌دار و نسخه‌دار Shared Request Context تعریف شود:
   - کلید/نوع Context
   - نسخه قرارداد
   - مالک تولید و مصرف‌کننده‌ها
   - مدل Mutation پس از Resolve
   - رفتار Missing/Invalid
   - جلوگیری از نشت داده بین Requestها
   هیچ‌کدام از این‌ها در قراردادهای فعلی وجود ندارد.

3. **مدل Ordering**
   آیا یک گراف سراسری Capability کافی است، یا Ordering باید per-host، per-pipeline-stage و per-extension-point باشد؟
   `CapabilityOrdering` فعلی عمومی است و برای Ocelot Pipeline، DelegatingHandlerها و Authentication Schemeها به‌طور یکسان معنا ندارد.

4. **مدل Composition و Adapter Ocelot 18**
   ADR-0002 هنوز Proposed است. باید تصمیم نهایی گرفته شود که:
   - کدام Hookهای Ocelot 18 پشتیبانی می‌شوند
   - ترتیب و Conflict Resolution چگونه است
   - DelegatingHandlerها چطور Route/Global انتخاب می‌کنند
   - خطاهای Ocelot چگونه به Diagnosticهای Plugin تبدیل می‌شوند
   بدون این تصمیم، `Gateway.Abstractions` قابل تبدیل به Host واقعی نیست.

5. **مدل Artifact Snapshot**
   Snapshot باید به مدل چندفایلی `ocelot.json` + `bitwrite.extensions.json` + `manifest.json` با Plugin lock منتقل شود.
   Blueprint §9 این مدل را می‌خواهد، اما پیاده‌سازی فعلی فقط یک Content/Hash دارد. این تغییر یک جایگزینی مستقیم است و نیازی به Backward Compatibility با Snapshotهای قبلی یا تبدیل سازگار داده‌های محیط توسعه ندارد. Snapshot و Publication همچنان Plugin-aware می‌مانند.

6. **مالکیت Schema در Manifest**
   آیا Schema و Default Configuration باید در Manifest اعلانی باشند یا از Implementation خوانده شوند؟
   Blueprint Manifest را Self-describing می‌خواهد؛ پیاده‌سازی فعلی آن‌ها را از `IConfigurationCapability` می‌گیرد. این انتخاب باید صریح و نسخه‌بندی شود.

7. **میزان افشای `IServiceProvider` در Lifecycle**
   `RuntimeLifecycleContext` مستقیماً `IServiceProvider` می‌دهد.
   `RuntimeLifecycleContext.cs:82-85`
   باید تصمیم گرفته شود که این سطح از دسترسی با اصل «Controlled Context» سازگار است یا باید به یک Registry محدودتر تبدیل شود.

---

## ۵. اولویت‌بندی پیشنهادی

**P0 — بدون این‌ها معماری هدف محقق نمی‌شود**
- ساخت Runtime Plugin Host واقعی و اتصال `IRuntimePlugin`/`IRuntimeCapability` به Gateway.
- جایگزینی مستقیم Control Plane از `IOcelotPlugin` به `IConfigurationPlugin`/`PluginManifest` و حذف مسیر قدیمی.
- Plugin-aware کردن Snapshot/Publication با Extension Manifest، Capability Lock و Runtime Inventory، بدون وابستگی به مدل قدیمی.

**P1 — برای صحت و قابلیت اتکا**
- اتصال `PluginManifestValidator` و `CapabilityDependencyValidator` به Discovery، Snapshot Validation، Publication Preflight و Gateway Startup.
- رفع ابهام Identity در `IRuntimePluginCatalog`.
- تعریف قرارداد Shared Request Context برای Consumer.
- اعمال `CapabilityType` در Runtime Registration.

**P2 — حذف و هم‌راستایی**
- حذف `PluginCapability` قدیمی و همهٔ مدل‌های وابسته به `IOcelotPlugin`؛ هیچ Adapter یا Compatibility Layer ساخته نشود.
- اگر `OcelotCapabilityResolver` باقی می‌ماند، نام آن به Catalog ویژگی‌های Ocelot تغییر کند؛ این نوع Plugin Capability نیست و نباید با مدل قدیمی Plugin یکی شود.
- بازنویسی مستقیم Sample قدیمی RateLimiting برای عدم ارجاع به Domain و عدم استفاده از قرارداد قدیمی.
- افزودن Hybrid Sample و Consumer/Rate Limiting Sample.
- تکمیل متادیتای Schema/Default در Manifest یا مستندسازی صریح تصمیم جایگزین.

---

## ۶. جمع‌بندی

نقطه قوت اصلی، **کیفیت قراردادهای عمومی جدید** است: مدل Capability، تفکیک Host/Scope، Diagnostics و گراف وابستگی/ترتیب در سطح طراحی خوب هستند. نقطه ضعف اصلی، **عدم اتصال این قراردادها به مسیر تولید و اجرا** است. بنابراین وضعیت فعلی را می‌توان این‌طور خلاصه کرد:

> «Plugin/Capability Architecture» در لایه SDK و Abstractions ساخته شده است، اما «Plugin/Capability Runtime and Control Plane Integration» هنوز پیاده‌سازی نشده است.

هیچ تغییری در کد اعمال نشد.
