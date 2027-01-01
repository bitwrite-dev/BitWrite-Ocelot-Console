# معماری اکوسیستم Plugin در BitWrite Ocelot Console

**وضعیت سند:** معماری مبنا ــ تصمیم‌های بنیادین تأییدشده، جزئیات فنی
تکمیلی در دست طراحی\
**محصول:** BitWrite Ocelot Console\
**دامنه:** مدیریت، نصب، پیکربندی، انتشار، بارگذاری و اجرای Pluginها در
Ocelot Gateway\
**تاریخ:** ۱۰ دسامبر ۲۰۲۶

------------------------------------------------------------------------

## 1. هدف و دامنه

BitWrite Ocelot Console یک Control Plane برای مدیریت چرخه عمر پیکربندی و
قابلیت‌های اجرایی Ocelot Gateway است. اکوسیستم Plugin به این Control
Plane امکان می‌دهد رفتار Gateway را با بسته‌های مستقل توسعه‌پذیر گسترش دهد؛
بدون آنکه برای نصب یا به‌روزرسانی هر Plugin لازم باشد خود Gateway Host
مجدداً توسعه و منتشر شود.

این سند مدل مفهومی و اصول معماری مورد توافق را تعریف می‌کند. هدف آن ایجاد
یک مرجع مشترک برای طراحی APIها، مدل داده، Dashboard، Snapshot، Plugin
Repository و Gateway Runtime است.

این سند در مورد مواردی که هنوز تصمیم نهایی ندارند، صریحاً از برچسب
«نیازمند تصمیم» استفاده می‌کند. این موارد نباید در پیاده‌سازی به‌صورت
پیش‌فرض و بدون بررسی تثبیت شوند.

### 1.1 خارج از دامنه

موارد زیر هدف این معماری نیستند:

-   تبدیل BitWrite به یک سیستم مدیریت عمومی برای چند نوع Gateway مستقل
    از Ocelot.
-   قرار دادن Metadata اختصاصی BitWrite در فایل استاندارد `ocelot.json`.
-   اجرای Pluginها در Sidecar یا Agent جداگانه.
-   فراهم کردن Sandbox امنیتی برای اجرای کد Pluginهای غیرقابل اعتماد.
-   الزام به Hot Reload کردن کد Plugin درون فرایند فعال Gateway.
-   تبدیل Capability به واحد اصلی نصب، فعال‌سازی یا پیکربندی در
    Dashboard.

------------------------------------------------------------------------

## 2. اصول بنیادین معماری

### 2.1 Plugin واحد اصلی معماری است

Plugin مفهوم اصلی و قابل مشاهده در اکوسیستم است. توسعه‌دهنده یک Plugin را
به‌عنوان یک بسته مستقل ایجاد و منتشر می‌کند. این بسته می‌تواند شامل موارد
زیر باشد:

-   Runtime Implementation
-   Plugin Manifest
-   Configuration Schema
-   وابستگی‌های مورد نیاز
-   منابع و Metadata لازم برای نصب و اجرا

مدل عمومی محصول باید حول Plugin طراحی شود؛ نه حول Capability.

ممکن است در پیاده‌سازی داخلی یک Plugin چند جزء یا قابلیت فنی وجود داشته
باشد، اما این موضوع به‌تنهایی دلیل کافی برای تبدیل Capability به یک مفهوم
محوری در مدل محصول، Dashboard یا چرخه عمر Plugin نیست.

**قاعده معماری:** فقط زمانی باید یک abstraction جدید مانند Capability
وارد طراحی شود که یک نیاز فنی واقعی و اثبات‌شده وجود داشته باشد و مدل
Plugin به‌تنهایی پاسخ‌گوی آن نباشد.

### 2.2 استقلال Plugin از Gateway Host

Plugin باید بسته‌ای مستقل و قابل نصب باشد. توسعه‌دهنده Plugin بتواند کد
اجرایی، سرویس‌های مورد نیاز و Middleware یا Handlerهای اختصاصی خود را
پیاده‌سازی کند.

نصب یا به‌روزرسانی Plugin نباید مستلزم Build مجدد BitWrite Gateway Host
باشد. Gateway Runtime باید یک SDK و قرارداد پایدار برای Pluginها ارائه
کند و بتواند بسته‌های سازگار را در زمان راه‌اندازی یا اعمال Snapshot
بارگذاری کند.

### 2.3 اجرای درون‌فرایندی و مدل اعتماد

Pluginها درون فرایند Gateway اجرا می‌شوند و می‌توانند به منابع و سرویس‌های
مجاز Host دسترسی داشته باشند. این مدل، اجرای کد مورد اعتماد را فرض
می‌کند.

بارگذاری Assembly یا استفاده از `AssemblyLoadContext` به‌تنهایی Sandbox
امنیتی ایجاد نمی‌کند. بنابراین:

-   Pluginها باید از منابع مورد اعتماد نصب شوند.
-   سازگاری و هویت بسته باید بررسی شود.
-   مرزهای SDK و امکاناتی که Plugin می‌تواند از Host دریافت کند باید مشخص
    باشند.
-   نباید اجرای کد ناشناس یا غیرقابل اعتماد به‌عنوان یک قابلیت امن معرفی
    شود.

### 2.4 جدایی Configuration استاندارد Ocelot از تنظیمات اختصاصی Plugin

فایل تولیدشده `ocelot.json` باید همچنان یک پیکربندی معتبر و قابل فهم
برای Ocelot باشد.

تنظیمات اختصاصی Plugin و Metadata مورد نیاز Runtime نباید به‌صورت فیلدهای
اختصاصی و ناشناخته وارد `ocelot.json` شوند. این اطلاعات باید در مدل داده
و محتوای Snapshot، جدا از پیکربندی استاندارد Ocelot، نگهداری شوند.

### 2.5 یکسان بودن وضعیت اجرایی همه Nodeهای یک Environment

تمام Gateway Nodeهای متعلق به یک Environment باید به Publication
انتخاب‌شده توسط `CurrentVersion` همان Environment (Release مطلوب جاری)
همگرا شوند و نسخه و محتوای دقیق Package یکسان و Configuration
مؤثر یکسانی داشته باشند.

Release یک‌بار برای Environment منتشر می‌شود؛ محدوده Activation با فهرست
دستی Nodeها محدود نمی‌شود. هر Node هویت پایدار مستقل خود را دارد و می‌تواند Restart یا به‌صورت صریح
Decommission شود. Offline موقت به معنی حذف Node نیست؛ Node پس از اتصال
مجدد و Reconciliation باید به CurrentVersion همان Environment همگرا شود.
Provisioning هویت Pod و Autoscaling مختص Kubernetes به طراحی بعدی موکول است. `CurrentVersion` لزوماً
جدیدترین Publication از نظر زمانی نیست: پس از Rollback می‌تواند به
Publication تاریخی قدیمی‌تری ارجاع دهد.

فعال‌سازی یا انتخاب نسخه Plugin به‌صورت مستقل برای هر Node مجاز نیست.
تفاوت‌های احتمالی Environment باید در چارچوبی جداگانه و با قواعد صریح
تعریف شوند؛ نباید به Override مستقل Plugin در سطح Node منجر شوند.

------------------------------------------------------------------------

## 3. مدل مفهومی

اجزای اصلی اکوسیستم عبارت‌اند از:

  -----------------------------------------------------------------------
  مفهوم                               مسئولیت
  ----------------------------------- -----------------------------------
  Plugin Package                      بسته مستقل قابل نصب شامل کد اجرایی
                                      و منابع مورد نیاز

  Plugin Manifest                     معرفی هویت، نسخه و اطلاعات سازگاری
                                      و وابستگی Plugin

  Configuration Schema                تعریف ساختار و قواعد اعتبارسنجی
                                      تنظیمات Plugin

  Plugin Configuration                مقادیر تنظیم‌شده برای یک Plugin در
                                      محدوده مجاز

  Plugin Repository                   نگهداری و توزیع نسخه‌های منتشرشده
                                      Plugin Package

  Installed Plugin                    بسته‌ای که در محیط مدیریتی/اجرایی در
                                      دسترس نصب قرار گرفته است

  Active Plugin                       Plugin نصب‌شده‌ای که در Configuration
                                      مؤثر فعال شده است

  Snapshot                            تصویر تغییرناپذیر از وضعیت مورد
                                      انتظار برای انتشار و اجرای Gateway

  Environment                         محدودهٔ استقرار جداگانه با یک
                                      اشاره‌گر معتبر CurrentVersion به
                                      Publication انتخاب‌شده

  Publication                         ثبت یک Release تغییرناپذیر برای
                                      دقیقاً یک Snapshot در یک Environment؛
                                      حداکثر یک Publication برای هر Snapshot
                                      در هر Environment

  Release                             Configuration اوکلوت یک Snapshot
                                      به‌همراه Plugin Execution Plan دقیق
                                      همان Snapshot

  Latest Publication                  جدیدترین Publication ایجادشده در
                                      تاریخچه Environment؛ نه لزوماً
                                      Publication انتخاب‌شده توسط
                                      CurrentVersion

  CurrentVersion                      اشاره‌گر معتبر به Publication
                                      انتخاب‌شده به‌عنوان وضعیت مطلوب جاری
                                      Gateway؛ پس از Rollback می‌تواند به
                                      Publication تاریخی ارجاع دهد

  Activation                          بازیابی، تأیید و اعمال اتمیک Release
                                      توسط هر Node

  Gateway Runtime                     محیط بارگذاری، راه‌اندازی و اجرای
                                      Pluginها در Gateway Node
  -----------------------------------------------------------------------

### 3.1 Installed در برابر Active

نصب‌شدن و فعال‌بودن دو وضعیت مستقل‌اند:

-   **Installed:** بسته Plugin در دسترس است و می‌توان آن را در
    Configuration استفاده کرد.
-   **Active:** Plugin در Configuration مؤثر فعال شده و باید در Runtime
    اجرا شود.

نصب Plugin به‌تنهایی نباید باعث اجرای آن یا تغییر رفتار Gateway شود.

Plugin نصب‌شده اما غیرفعال:

-   در فهرست Pluginهای قابل استفاده Dashboard وجود دارد.
-   می‌تواند بعداً در Configuration فعال شود.
-   نباید وارد Snapshot شود.
-   نباید صرفاً به دلیل نصب بودن، در Gateway Runtime بارگذاری یا اجرا
    شود.

**قاعده قطعی:** Snapshot فقط Pluginهای فعال را شامل می‌شود.

------------------------------------------------------------------------

## ۳.۱ تفکیک ثبت در Control Plane از وضعیت Gateway Runtime

Metadata مربوط به Plugin، ثبت آن در Control Plane، Configuration و
مشاهدات Gateway Runtime ابعاد مستقلی هستند. این موارد نباید در یک وضعیت
مبهم مانند `Installed`، `Enabled` یا `Available` ادغام شوند.

### Metadata و کشف Plugin در Catalog

Manifest هویت پایدار Plugin، گروه، نسخه Package، الزامات سازگاری،
Configuration Schema و اطلاعات توصیفی آن را مشخص می‌کند. کشف یا خواندن
Manifest فقط به معنی در دسترس بودن Metadata برای Control Plane است؛
این عمل Plugin را برای مدیریت ثبت نمی‌کند و وجود Package روی هیچ Gateway
را اثبات نمی‌کند.

### ثبت در Control Plane

Registration یک رکورد مدیریتی صریح در Control Plane برای هویت پایدار
Plugin و Metadata اعتبارسنجی‌شده آن است. ثبت‌شدن یعنی Plugin برای
Control Plane شناخته‌شده است و می‌تواند در Workflowهای مدیریتی و
Configuration مربوط به خود شرکت کند.

Registration به معنی Download، انتقال، نصب، Load، Initialize یا
Activation شدن Package روی هیچ Gateway Node نیست. Control Plane نباید
این واقعیت‌ها را از Registration، کشف Manifest، Configuration یا
قرارگرفتن Plugin در Snapshot استنتاج کند.

Activation مربوط به Plugin همان تصمیم مستقل Configuration در PE-04
است. نباید یک وضعیت Lifecycle رقیب مانند `Enabled` در سطح Plugin ایجاد
شود که سلسله‌مراتب تأییدشده Activation را تکرار یا Override کند.

### Inventory گزارش‌شده توسط Gateway

وضعیت Deployment Package و Runtime باید توسط هر Gateway Node گزارش شود.
این وضعیت‌ها متعلق به Registration در Control Plane نیستند و از
Configuration مطلوب نیز استنتاج نمی‌شوند.

مدل Inventory باید واقعیت‌های زیر را از هم متمایز نگه دارد:

- **Package present:** نسخه دقیق Package مربوط به Plugin روی Node در
  دسترس است.
- **Runtime registered:** Gateway Runtime، Package و هویت Plugin آن را
  شناسایی کرده است.
- **Initialized:** Plugin با موفقیت در Runtime راه‌اندازی شده است.
- **Compatible:** Package با نسخه Runtime/SDK و الزامات Host سازگار است.
- **Healthy:** Node در حال حاضر Plugin را عملیاتی گزارش می‌کند.
- **Active:** Plugin در Release دقیقی که روی همان Node اعمال شده حضور
  دارد و Activation اجرایی آن موفق بوده است.

این موارد مشاهدات مستقل‌اند و یک State Machine خطی و اجباری نیستند.
برای مثال Package ممکن است موجود اما ناسازگار باشد؛ Plugin ممکن است
Initialize شده اما ناسالم باشد؛ یا سازگار باشد اما در Release جاری فعال
نباشد. وضعیت Active وابسته به Release است و باید با هویت دقیق Publication
و Snapshot مرتبط شود؛ وجود Package به‌تنهایی Active بودن را ثابت نمی‌کند.

### شواهد هر Node، تازگی اطلاعات و وضعیت نامشخص

هر مشاهده Inventory متعلق به یک Gateway Node مشخص است و باید به Session
یا Heartbeat جاری آن Node مرتبط باشد تا گزارش‌های قدیمی یا منسوخ نتوانند
وضعیت جدیدتر را بازنویسی کنند. زمان مشاهده، تازگی اطلاعات و Diagnosticهای
ساختاریافته و فاقد Secret نیز در صورت وجود باید حفظ شوند.

نبود گزارش، منقضی‌شدن Heartbeat یا قدیمی‌بودن گزارش به معنی
**Unknown / Stale** است؛ نه **Not installed**، نه **Unhealthy** و نه
**Inactive**. وضعیت منفی فقط زمانی نمایش داده می‌شود که Gateway آن را
صریحاً گزارش کرده یا قرارداد Gateway آن را به‌طور قابل اتکا اثبات کند.
Control Plane باید نبود یا کهنگی شواهد را آشکار کند و آن را بی‌صدا به
ادعای مثبت یا منفی درباره Deployment تبدیل نکند.

### وضعیت مطلوب در برابر وضعیت مشاهده‌شده

Control Plane مالک Registration و Configuration مطلوب Plugin است.
Environment Publication و Snapshot تغییرناپذیر، Release مطلوب را تعیین
می‌کنند. هر Gateway Node مالک شواهد مربوط به Package و وضعیت Runtime
مشاهده‌شده خود است و مستقلاً به `CurrentVersion` همان Environment
همگرا می‌شود.

Gateway Inventory صرفاً برای مشاهده وضعیت عملیاتی است. این اطلاعات
نباید محدوده Publication سراسری Environment را محدود کند، به Preflight
اجباری و زنده تبدیل شود یا Publication موفق را به Failed تغییر دهد.
اعتبارسنجی Snapshot پیش از Publication در Control Plane انجام می‌شود؛
سازگاری Package و Runtime هنگام Activation توسط هر Gateway بررسی می‌شود.

Control Plane نباید فرمان نصب یا Deployment Package را ارائه کند؛ مگر
اینکه یک سازوکار مستقل و تأییدشده توزیع Package واقعاً آن عملیات را انجام
دهد. نام‌گذاری و مستندسازی APIهای Registration و Configuration باید
دقیقاً با رفتار واقعی آن‌ها مطابقت داشته باشد.

------------------------------------------------------------------------

## 4. گروه‌بندی Pluginها

هر Plugin دقیقاً به یکی از دو گروه زیر تعلق دارد. این گروه‌بندی در سطح خود
Plugin تعیین می‌شود و به جزء داخلی یا قابلیت احتمالی آن وابسته نیست.

### 4.1 Gateway Plugins

این Pluginها در سطح تنظیمات Gateway مدیریت می‌شوند و رفتار یا زیرساخت
مشترک Gateway را فراهم می‌کنند.

نمونه‌ها:

-   OpenTelemetry
-   ELK Logging
-   Keycloak Provider

این Pluginها فقط در بخش تنظیمات مشترک Gateway در سطح Environment نمایش
داده و پیکربندی می‌شوند. تنظیمات مؤثر آن‌ها بین تمام Gateway Nodeهای همان
Environment یکسان است. در صفحه‌های Service و Route نمایش داده نمی‌شوند و از
مدل ارث‌بری Service/Route استفاده نمی‌کنند.

### 4.2 Service/Route Plugins

این Pluginها برای رفتار مرتبط با Serviceها و Routeها استفاده می‌شوند.

نمونه‌ها:

-   Rate Limiting
-   یک Authentication Provider سفارشی در سطح Service/Route که در
    Schemeهای Native مربوط به ASP.NET Core/Ocelot در Gateway وجود ندارد

احراز هویت استاندارد JWT Bearer یک قابلیت Native در Gateway Host است.
Gateway، Scheme واقعی با نام `Bearer` را هنگام راه‌اندازی ثبت می‌کند و
Route از طریق `AuthenticationProviderKey` متعلق به Ocelot به آن ارجاع
می‌دهد. احراز هویت استاندارد JWT یک Plugin نیست و نباید به Registration یا
Activation یک Plugin وابسته باشد. Plugin فقط زمانی توجیه دارد که
Deployment به Authentication Provider یا رفتار سفارشی دیگری نیاز داشته
باشد که در یکپارچه‌سازی Native مربوط به Gateway/Ocelot فراهم نشده است.

یک Plugin از این گروه می‌تواند در سطح Service یا Route پیکربندی شود.
Service برای گروه‌بندی Routeها و اعمال یک پیکربندی مشترک بر آن‌ها به کار
می‌رود.

### 4.3 قواعد گروه‌بندی

-   هر Plugin دقیقاً یک گروه دارد.
-   گروه‌بندی در سطح Plugin انجام می‌شود.
-   تمام اجزای داخلی Plugin از گروه همان Plugin پیروی می‌کنند.
-   یک Plugin نمی‌تواند هم‌زمان Gateway Plugin و Service/Route Plugin
    باشد.
-   Gateway Plugins وارد مدل ارث‌بری Service/Route نمی‌شوند.
-   Service/Route Plugins در هر دو صفحه Service و Route قابل مدیریت‌اند.

------------------------------------------------------------------------

## 5. محدوده‌های Activation و Configuration مربوط به Plugin

این بخش سلسله‌مراتب تأییدشده Activation برای هر دو گروه Plugin و قواعد
Configuration قابل اعمال بر آن‌ها را تعریف می‌کند. Resolve کردن Activation
و Resolve کردن Configuration دو عملیات مستقل هستند.

### 5.1 سلسله‌مراتب Activation

Scopeهای Activation عبارت‌اند از `Gateway`، `Service` و `Route`.
زنجیره قابل اعمال به گروه Plugin بستگی دارد:

- **Gateway Plugins:** فقط `Gateway`
- **ServiceRoute Plugins:** `Gateway → Service → Route`

`Gateway` ریشه سلسله‌مراتب Activation و محل تصمیم مطلوب مشترک در سطح
Environment است، نه هویت یک Node مستقل. هر Node اجراشونده رکورد Gateway و
GatewayId پایدار خودش را دارد؛ بااین‌حال تمام Nodeهای همان Environment از
وضعیت Activation مطلوب یکسانی استفاده می‌کنند.

وضعیت Activation در هر Scope یکی از موارد زیر است:

- `Inherit`: در این Scope تصمیم صریحی گرفته نشده و نزدیک‌ترین تصمیم معتبر
  در Scope والد اعمال می‌شود.
- `Enabled`: Plugin در این Scope فعال است.
- `Disabled`: Plugin در این Scope غیرفعال است.

نزدیک‌ترین وضعیت صریح در زنجیره قابل اعمال، وضعیت مؤثر را تعیین می‌کند.
در Scope ریشه `Gateway` والد وجود ندارد؛ بنابراین `Inherit` در این سطح
معتبر نیست. اگر برای Plugin هیچ Binding فعالی در Gateway ثبت نشده باشد،
وضعیت مؤثر `Disabled` است؛ نصب Plugin به‌تنهایی آن را فعال نمی‌کند.
Scopeهای Service و Route می‌توانند وضعیت تصمیم‌گیری‌شده در سطح والد را
Override کنند.

Gateway Plugin فقط در Scope مربوط به Gateway دارای Binding فعال‌سازی
می‌شود. ServiceRoute Plugin می‌تواند در Scopeهای Gateway، Service و Route
دارای Binding باشد. Binding در Scope نامعتبر برای گروه Plugin باید رد شود.

**مرز اصطلاحات:** `Gateway` ریشه Activation در BitWrite است؛ این مفهوم
نه هویت یک Gateway Node مستقل است و نه همان `GlobalConfiguration` در Ocelot.

**تفکیک اصطلاحات:** `Global` یک Scope فعال‌سازی Plugin در BitWrite است.
این مفهوم با `GlobalConfiguration` در Ocelot یکسان نیست. `GlobalConfiguration`
یک هدف مشارکت در پیکربندی Ocelot است و نباید Scope فعال‌سازی تلقی شود.

### 5.2 رابطه Service و Route

Service مجموعه‌ای از Routeها را گروه‌بندی می‌کند. مدیر سیستم می‌تواند یک
ServiceRoute Plugin را یک‌بار در سطح Service پیکربندی کند تا تنظیمات آن
برای Routeهای عضو Service مؤثر باشد.

در صورت وجود Configuration همان Plugin در سطح Route، Configuration سطح
Route اولویت دارد.

### 5.3 جایگزینی کامل Configuration

Override در سطح Route به معنی جایگزینی کامل Configuration سطح Service
برای همان Plugin است؛ نه ادغام فیلدبه‌فیلد.

مثال:

- در Service، Plugin مربوط به Rate Limiting با تنظیمات مشخصی پیکربندی شده است.
- Route شماره ۱ تنظیمات اختصاصی Rate Limiting دارد.
- Route شماره ۱ فقط از Configuration خودش استفاده می‌کند.
- Route شماره ۲ که Configuration اختصاصی ندارد، Configuration سطح Service
  را به ارث می‌برد.

Configuration یک Plugin نباید روی Configuration سایر Pluginها اثر بگذارد.

### 5.4 استقلال Activation از Configuration

وضعیت Activation و منبع Configuration به‌صورت مستقل Resolve می‌شوند.
Route می‌تواند Pluginای را که در Service صریحاً غیرفعال شده است، در سطح
خود فعال کند. اگر Route Configuration محلی نداشته باشد، Configuration
معتبر سطح Service همچنان منبع انتخاب‌شده خواهد بود.

ذخیره Configuration محلی در حالتی که Activation برابر `Inherit` است،
به‌خودی‌خود وضعیت فعال‌سازی ارث‌رسیده را تغییر نمی‌دهد. Configuration
هنگام ذخیره اعتبارسنجی می‌شود، حتی اگر Plugin در آن لحظه غیرفعال باشد.

سلسله‌مراتب Activation به‌طور خودکار Scopeهای جدیدی برای Configuration
ایجاد نمی‌کند. طبق قواعد فعلی:

- Configuration مربوط به Gateway Plugin فقط در منبع تنظیمات مشترک Gateway در سطح Environment نگهداری می‌شود و بین همه Nodeها یکسان است.
- Configuration مربوط به ServiceRoute Plugin در سطح Service یا Route
  نگهداری می‌شود؛ Configuration سطح Route به‌طور کامل جایگزین Service است.
- اگر هیچ‌یک از Scopeهای مجاز Configuration ارائه نکنند، قواعد موجود Schema
  و وضعیت‌های `None` / `Optional` / `Required` اعمال می‌شوند.

گسترش آتی محل Configuration مربوط به ServiceRoute Plugin به Global یا
Gateway نیازمند تصمیم صریح جداگانه است و نباید از سلسله‌مراتب Activation
استنباط شود.

### 5.5 Gateway Plugins

Configuration مربوط به Gateway Plugin فقط در منبع تنظیمات مشترک Gateway در
سطح Environment انجام می‌شود. Activation آن فقط در ریشه Gateway تعیین
می‌شود و برای تمام Nodeهای همان Environment یکسان است؛ اما هرگز وارد
ارث‌بری Service یا Route نمی‌شود.

------------------------------------------------------------------------

## 6. Plugin Package و Manifest

### 6.1 ساختار مفهومی بسته

Plugin Package یک واحد مستقل برای انتشار و نصب است. حداقل محتوای مفهومی
آن عبارت است از:

-   Assemblyها و فایل‌های اجرایی مورد نیاز
-   Manifest
-   Configuration Schema
-   وابستگی‌های مورد نیاز Plugin
-   منابع جانبی مورد نیاز در زمان اجرا

ساختار فیزیکی نهایی بسته، قالب بسته‌بندی، نام‌گذاری فایل‌ها و قرارداد دقیق
Manifest هنوز نیازمند تصمیم فنی است.

### 6.2 اطلاعات Manifest

Manifest باید حداقل امکان شناسایی موارد زیر را فراهم کند:

-   شناسه پایدار Plugin
-   نام نمایشی و توضیحات
-   شناسهٔ اختیاری آیکون Control Plane بر اساس نام آیکون پشتیبانی‌شدهٔ Lucide
-   نسخه Plugin
-   گروه Plugin: `Gateway` یا `ServiceRoute`
-   نسخه‌های SDK/Runtime سازگار
-   نقطه ورود یا اطلاعات لازم برای بارگذاری Runtime
-   وابستگی‌های Plugin، در صورت وجود

Metadata آیکون اختیاری و صرفاً نمایشی است و نام آن باید با قالب kebab-case کوچک از میان آیکون‌های Lucide پشتیبانی‌شده باشد. در صورت نبودن یا پشتیبانی‌نشدن آیکون، Control Plane آیکون پیش‌فرض را نمایش می‌دهد. SVG، HTML، Data URL و URL تصویر خارجی به‌عنوان آیکون Manifest پذیرفته نمی‌شوند.

قواعد دقیق نسخه‌بندی، وابستگی‌ها، سیاست سازگاری و قالب Manifest در مرحله
طراحی قرارداد Plugin SDK نهایی می‌شوند.

### 6.3 Configuration Schema

هر Plugin باید Schema تنظیمات خودش را ارائه کند تا Dashboard و Control
Plane بتوانند:

-   ساختار تنظیمات را بشناسند.
-   ورودی‌ها را اعتبارسنجی کنند.
-   تنظیمات نامعتبر را پیش از انتشار Snapshot رد کنند.
-   تنظیمات Plugin را مستقل از ساختار داخلی کد اجرایی آن مدیریت کنند.

قالب Schema و سطح پشتیبانی از ویژگی‌های آن هنوز نیازمند تصمیم فنی است.

------------------------------------------------------------------------

## 7. Plugin Repository و چرخه عمر Package

### 7.1 مسئولیت Repository

Plugin Repository محل نگهداری نسخه‌های منتشرشده Plugin Package است.
Repository از Snapshot مستقل است.

Repository بسته‌های اجرایی را نگهداری و در اختیار فرآیند نصب یا Gateway
Node قرار می‌دهد. Gateway Node می‌تواند بسته‌های لازم را از منبع توزیع
دریافت و Cache کند.

### 7.2 نصب Plugin

نصب به معنی در دسترس قرار گرفتن یک نسخه از Plugin برای استفاده در
Configuration است.

نصب به‌تنهایی:

-   Plugin را فعال نمی‌کند.
-   باعث ورود Plugin به Snapshot نمی‌شود.
-   باعث اجرای Plugin در Gateway Runtime نمی‌شود.
-   به‌خودی‌خود رفتار Gateway را تغییر نمی‌دهد.

### 7.3 فعال‌سازی و انتشار

Plugin پس از نصب می‌تواند در Configuration مربوط فعال شود. پس از
اعتبارسنجی و انتشار Snapshot، نسخه فعال آن بخشی از وضعیت مورد انتظار
Gateway خواهد بود.

**Publication در سطح Environment است.** یک Publication دقیقاً یک Release
تغییرناپذیر برای Environment ثبت می‌کند. Publication تازه‌ایجادشده
Latest Publication می‌شود و معمولاً به‌عنوان `CurrentVersion` انتخاب
می‌شود. Rollback می‌تواند بعداً Publication تاریخی قدیمی‌تری را به‌عنوان
`CurrentVersion` انتخاب کند بدون ایجاد Publication جدید. یک Snapshot در
هر Environment حداکثر یک‌بار منتشر می‌شود؛ Publication جدید برای همان
Snapshot نیازمند هویت Snapshot جدید است. خود Publication هیچ Gateway
Nodeای را فعال نمی‌کند و منتظر Online بودن Nodeها نمی‌ماند. هر Gateway
Node در آن Environment به‌صورت مستقل از طریق Startup Recovery،
Notification و Reconciliation دوره‌ای به Publication مورد ارجاع
`CurrentVersion` همگرا می‌شود. به §9.11 مراجعه کنید.

### 7.4 حذف یا Uninstall

حذف Package نباید باعث شکستن Snapshotهای قابل استفاده یا
Configurationهای موجود شود.

حذف Package مجاز نیست اگر:

-   یک Draft موجود همچنان به آن Plugin یا نسخه آن ارجاع می‌دهد.
-   Configuration جاری از آن Plugin استفاده می‌کند و هنوز Snapshot
    جایگزین منتشر نشده است.
-   هر Snapshot نگهداری‌شده‌ای که برای Rollback قابل استفاده است به آن
    Package ارجاع می‌دهد.

فرآیند مفهومی حذف:

1.  Plugin از Configurationهای جاری حذف یا غیرفعال شود.
2.  Snapshot جدیدی منتشر شود که دیگر Plugin را فعال نمی‌کند.
3.  ارجاع‌های باقی‌مانده در Draftها و Snapshotهای نگهداری‌شده بررسی شوند.
4.  پس از حذف یا انقضای تمام ارجاع‌های معتبر، Package قابل حذف باشد.

**قاعده قطعی:** وجود Plugin در Snapshot تاریخیِ نگهداری‌شده برای Rollback،
مانع حذف Package مورد نیاز آن Snapshot است.

سیاست Retention Snapshotها و رفتار حذف نسخه‌های Package باید در طراحی
Storage و Rollback تعیین شود.

------------------------------------------------------------------------

## 8. Snapshot و محتوای آن

### 8.1 نقش Snapshot

Snapshot توصیف تغییرناپذیری از وضعیت مورد انتظار Gateway برای انتشار
است. Snapshot باید مشخص کند Gateway پس از اعمال آن چه پیکربندی استاندارد
Ocelot و چه Pluginهای فعالی را اجرا کند.

Snapshot فهرست تمام Packageهای نصب‌شده نیست.

### 8.2 محتوای Plugin در Snapshot

برای هر Plugin فعال، Snapshot باید اطلاعات لازم برای بازیابی دقیق وضعیت
اجرایی را ثبت کند؛ از جمله:

-   Plugin ID
-   نسخه دقیق Plugin
-   Hash محتوای Package
-   Configuration مؤثر Plugin
-   اطلاعات لازم برای تشخیص سازگاری و بارگذاری آن

جزئیات Serialization و مدل داده نهایی در طراحی Snapshot Schema تعیین
می‌شود.

### 8.3 عدم حضور Plugin غیرفعال

Plugin نصب‌شده اما غیرفعال نباید در Snapshot ثبت شود؛ نه به‌عنوان Plugin
اجرایی و نه صرفاً به‌عنوان یک Package نصب‌شده.

در نتیجه Snapshot فقط مجموعه Pluginهایی را نگه می‌دارد که واقعاً باید در
Runtime اجرا شوند.

### 8.4 Package در Snapshot ذخیره نمی‌شود

فایل DLL یا بایت‌های Plugin Package نباید داخل Snapshot قرار گیرند.

Snapshot فقط به نسخه و محتوای دقیق Package ارجاع می‌دهد. خود Package در
Plugin Repository نگهداری می‌شود.

این جدایی مزایای زیر را دارد:

-   Snapshot سبک‌تر و مستقل از باینری‌های اجرایی باقی می‌ماند.
-   Repository مسئول نگهداری و توزیع Packageها است.
-   Snapshot هویت دقیق Package مورد نیاز را مشخص می‌کند.
-   Rollback می‌تواند همان Package دقیق را دوباره بازیابی کند.

### 8.5 Hash و هویت دقیق Package

نسخه به‌تنهایی برای تشخیص بایت‌های دقیق یک Package کافی نیست. Snapshot
باید Hash محتوای Package را نیز ثبت کند؛ برای مثال SHA-256.

Gateway Node باید Package دریافتی را با Hash ثبت‌شده در Snapshot تطبیق
دهد تا از اجرای محتوای متفاوت با محتوای مورد انتظار جلوگیری شود.

### 8.6 Rollback

Rollback به معنی بازگرداندن Environment به وضعیت تعریف‌شده در یک Snapshot
قبلی است. Rollback باید Publication موجود و معتبری برای همان Snapshot و
همان Environment را هدف بگیرد. Snapshotی که هرگز در آن Environment منتشر
نشده است هدف معتبر Rollback نیست و Rollback هرگز Publication ایجاد نمی‌کند.
Rollback مقدار `CurrentVersion` همان Environment را به Publication تاریخی
انتخاب‌شده تغییر می‌دهد. برای Snapshotی که از قبل در آن Environment
Publication دارد، Publication تکراری ایجاد نمی‌شود و Nodeهای جداگانه
انتخاب نمی‌شوند. هر Node همان Release تاریخی را از طریق همان مسیر همگرایی
سایر Releaseها فعال می‌کند. اگر تاریخچه عملیات Rollback لازم باشد، مستقل
از رکورد تغییرناپذیر Publication ثبت می‌شود.

برای موفقیت Rollback، Packageهای مورد نیاز Snapshot قبلی باید همچنان در
Repository یا منبع توزیع قابل بازیابی باشند. بنابراین Retention Snapshot
و Retention Package به یکدیگر وابسته‌اند.

------------------------------------------------------------------------

## 9. Gateway Runtime و بارگذاری Plugin

### 9.1 مسئولیت Runtime Host

Gateway Runtime باید یک Plugin Runtime Host داشته باشد که مسئولیت‌های زیر
را بر عهده بگیرد:

-   دریافت وضعیت مورد انتظار از Snapshot
-   بازیابی Packageهای مورد نیاز
-   بررسی هویت و Hash Package
-   بررسی سازگاری Plugin با Runtime/SDK
-   بارگذاری Assemblyها و وابستگی‌ها
-   ثبت سرویس‌های Plugin در DI Container
-   ترکیب Middlewareها یا Handlerهای Plugin در Pipeline
-   ارائه Configuration مؤثر به Plugin
-   مدیریت خطاهای راه‌اندازی و وضعیت Pluginها

### 9.2 قرارداد Plugin SDK

Plugin SDK باید API پایدار و کنترل‌شده‌ای برای تعامل Plugin با Gateway
Host فراهم کند.

Plugin باید بتواند سرویس‌های مورد نیاز خود را ثبت کند و اجزای اجرایی خود
را از طریق قرارداد رسمی Host معرفی کند.

برای نمونه، یک Plugin مانند `log-elk` ممکن است:

-   یک Elasticsearch Client ثبت کند.
-   سرویس اختصاصی Logging داشته باشد.
-   Middleware یا Handler مربوط به ثبت رویدادهای درخواست را معرفی کند.
-   تنظیمات اختصاصی خود را از Configuration دریافت کند.

این مثال صرفاً مدل مفهومی است و امضای نهایی Interfaceها و Builderها را
تعیین نمی‌کند.

### 9.3 زمان بارگذاری و ترکیب Pipeline

ثبت سرویس‌ها و ترکیب Pipeline باید در مرحله راه‌اندازی یا اعمال وضعیت جدید
Runtime انجام شود؛ نه در میانه پردازش یک درخواست.

افزودن یا تغییر Plugin ممکن است به راه‌اندازی مجدد یا بازترکیب Runtime
نیاز داشته باشد. الزام به Hot Reload در نسخه اولیه این معماری وجود
ندارد.

### 9.4 محدودیت‌های Host

Plugin نباید امکان جایگزینی دلخواه سرویس‌های حیاتی Host یا تغییر
کنترل‌نشده چرخه عمر Gateway را داشته باشد.

SDK باید مرز مشخصی بین امکانات قابل توسعه و مسئولیت‌های انحصاری Host
تعریف کند.

### 9.5 Multiplexing و درخواست‌ها

Ocelot 20 از مسیرهای پردازش موازی و Multiplexing استفاده می‌کند. بنابراین
هر طراحی برای Context مشترک درخواست یا داده‌های وابسته به Request باید
رفتار Clone شدن `HttpContext`، اشتراک `RequestServices` و اجرای موازی
Branchها را در نظر بگیرد.

هیچ قرارداد Request Context نباید بدون اثبات ایمنی در برابر اجرای هم‌زمان
و شاخه‌های موازی وارد SDK شود.

قرارداد Request Context همچنان موضوعی مستقل برای طراحی فنی است. ترکیب و
ترتیب اجرای Pluginها مطابق قواعد تأییدشده زیر انجام می‌شود.

### 9.6 اجزای اجرایی Plugin و اجرای شرطی

هر Plugin می‌تواند چند Middleware مستقل و همچنین Handlerها و سرویس‌های
پشتیبان معرفی کند. تمام این اجزا بخش‌های داخلی Plugin مالک خود هستند.
توسعه‌دهنده برای آن‌ها واحدهای مستقل نصب یا فعال‌سازی ایجاد نمی‌کند.

ترتیب اجرای Middlewareهای داخلی هر Plugin را خود توسعه‌دهنده همان Plugin
تعیین می‌کند. Runtime Host ترکیب داخلی Plugin را به‌عنوان یک توالی اجرایی
متعلق به Plugin در نظر می‌گیرد و نیازی به شناخت منطق داخلی آن ندارد.

اجرای Pluginها با توجه به گروه آن‌ها انجام می‌شود:

- **Gateway Plugins:** در محدوده Gateway و بر اساس Configuration مؤثر
  Gateway اجرا می‌شوند.
- **ServiceRoute Plugins:** Runtime با توجه به فعال‌سازی و Configuration
  مؤثر Service/Route، Pluginهای مربوط به درخواست جاری را انتخاب می‌کند.
  اجزای یک Plugin نباید برای درخواستی اجرا شوند که در محدوده مؤثر آن،
  Plugin فعال نیست.

مسئولیت اعمال Activation Scope و انتخاب اجزای ServiceRoute Plugin بر عهده
Runtime است، نه کد داخلی Plugin. کد Plugin نباید برای تصمیم‌گیری درباره
اجرا، وضعیت فعال‌سازی Service/Route را بررسی کند یا مستقلاً Route جاری را
تشخیص دهد.

### 9.7 ترتیب بین Pluginها و نیازمندی‌های اجرایی

ترتیب اجرای Pluginهای مختلف توسط مدیر سیستم در Dashboard مربوط به
BitWrite Control Plane تعیین می‌شود. توسعه‌دهنده Plugin لازم نیست بداند
چه Pluginهای دیگری منتشر یا نصب شده‌اند و نباید شناسه Pluginهای دیگر یا
ترتیب اجرای بین آن‌ها را در کد خود Hard-code کند.

توسعه‌دهنده می‌تواند نیازمندی‌ها و مشارکت‌های اجرایی عمومی Plugin را در
Manifest اعلام کند:

- **Provides:** یک واقعیت، Context یا شرط اجرایی نام‌گذاری‌شده و مستند
  که Plugin فراهم می‌کند.
- **Requires:** یک واقعیت، Context یا شرط اجرایی نام‌گذاری‌شده و مستند
  که برای اجرای صحیح Plugin باید فراهم باشد.

این اعلان‌ها Metadata داخل Manifest هستند، نه موجودیت‌های مستقل
Capability و نه اجزای مستقلاً قابل مدیریت. آن‌ها نیازمندی و مشارکت را
بدون وابستگی به شناسه یک Plugin فراهم‌کننده مشخص بیان می‌کنند.

Control Plane ترتیب انتخاب‌شده توسط مدیر را با توجه به نیازمندی‌ها و
مشارکت‌های اعلام‌شده اعتبارسنجی می‌کند. این اعتبارسنجی می‌تواند بررسی کند
که برای هر نیازمندی، فراهم‌کننده واجد شرایطی در میان Pluginهای فعال وجود
دارد و ترتیب انتخاب‌شده، فراهم‌شدن آن را پیش از اجرای مصرف‌کننده تضمین
می‌کند. نبود فراهم‌کننده، اعلان‌های ناسازگار، محدودیت‌های متناقض یا
چرخه در قیود اجرایی نیز می‌توانند باعث رد اعتبارسنجی شوند.

اعلان‌های Manifest یک قرارداد هستند، نه اثبات رفتار واقعی پیاده‌سازی.
Control Plane فقط Metadata اعلام‌شده و برنامه اجرایی انتخاب‌شده را
اعتبارسنجی می‌کند؛ کد Plugin را اجرا یا بررسی نمی‌کند و نمی‌تواند تضمین
کند که Plugin در عمل واقعاً آنچه را اعلام کرده فراهم می‌کند.

Runtime ترتیب مؤثر و اعتبارسنجی‌شده‌ای را که Control Plane منتشر کرده
اجرا می‌کند و در زمان پردازش درخواست، ترتیب متفاوتی را مستقلاً اختراع
نمی‌کند. ترتیب Gateway Pluginها و ServiceRoute Pluginها مستقل است و
ترتیب کلی مشترکی بین دو گروه تعریف نمی‌شود. محل واقعی اجرای آن‌ها در
Pipeline تابع Stageهای پشتیبانی‌شده Ocelot است.

مدیر سیستم یک فهرست مرتب و مشترک از Gateway Pluginها را در منبع تنظیمات
Gateway در سطح Environment نگهداری می‌کند؛ تمام Nodeها از همان ترتیب استفاده
می‌کنند. برای ServiceRoute Pluginها، Control Plane یک فهرست مرتب و مشترک
در سطح خود نگهداری می‌کند که برای تمام Routeها اعمال می‌شود. برای ساخت
Plan هر Route، این فهرست به Pluginهای فعال همان Route محدود می‌شود و ترتیب
نسبی انتخاب‌شده حفظ می‌شود. Plan نهایی هر Route کاملاً Materialize شده
است؛ Runtime در هر درخواست Sorting، ارث‌بری یا ادغام Configuration انجام
نمی‌دهد.

اعتبارسنجی فهرست ترتیب سخت‌گیرانه است و پیش از تولید Plan معتبر انجام
می‌شود:

- هر Plugin فعال باید دقیقاً یک‌بار در فهرست ترتیب مربوط به خود حضور داشته
  باشد. نبود Plugin فعال در فهرست، خطای اعتبارسنجی است؛ Runtime نباید آن
  را بی‌صدا به انتهای ترتیب اضافه کند یا برای آن ترتیب مستقلی بسازد.
- وجود Plugin ID تکراری در فهرست ترتیب خطای اعتبارسنجی است؛ حتی اگر آن
  ورودی در حال حاضر به Plugin غیرفعال مربوط باشد.
- هر ورودی با Plugin ID ناشناخته یا ثبت‌نشده خطای اعتبارسنجی است.
- Plugin شناخته‌شده اما غیرفعال می‌تواند در فهرست مدیریتی ترتیب باقی بماند؛
  هنگام ساخت Plan مؤثر از فهرست حذف می‌شود و اجرا نخواهد شد.
- فهرست مشترک ServiceRoute برای هر Route به‌صورت مستقل Filter می‌شود و
  ترتیب نسبی Pluginهای فعال همان Route حفظ خواهد شد.

ترتیب هرگز از Plugin ID، ترتیب نصب Packageها یا Enumeration کاتالوگ
استخراج نمی‌شود. شکست اعتبارسنجی مانع تولید یا انتشار Plan معتبر است و
Plan ناقص نباید به‌عنوان خروجی موفق ارائه شود.

`Provides` و `Requires` همچنان Metadata عمومی Manifest هستند که فقط برای
اعتبارسنجی ترتیب انتخاب‌شده توسط مدیر استفاده می‌شوند. این اعلان‌ها Graph
از نوع Provider/Consumer ایجاد نمی‌کنند، به Plugin ID مشخصی وابسته
نیستند و ترتیب اجرا را به‌صورت خودکار تولید نمی‌کنند. برای هر Fact مورد
نیاز در یک Execution Plan مستقل، باید دقیقاً یک Plugin فعال و واجد شرایط
در همان Plan، `Provides` متناظر را اعلام کرده باشد. نبود فراهم‌کننده، خطای
Missing Provider است. وجود بیش از یک فراهم‌کننده فعال و واجد شرایط، خطای
Ambiguous Provider است. فراهم‌کننده یکتا باید پیش از هر Plugin نیازمند آن
Fact در فهرست مرتب مربوط اجرا شود؛ در غیر این صورت اعتبارسنجی شکست
می‌خورد. یک فراهم‌کننده می‌تواند همان Fact را برای چند Plugin نیازمند
تأمین کند. بخش Gateway، هر Plan مربوط به Route و سایر Planهای مستقل
جداگانه اعتبارسنجی می‌شوند؛ فراهم‌کننده در بخش دیگر یا Plan مربوط به
Route دیگر، نیاز این Plan را برآورده نمی‌کند.

این بررسی‌ها صرفاً Metadata اعلام‌شده و ترتیب انتخابی را اعتبارسنجی
می‌کنند. اعلان‌های Manifest قرارداد هستند، نه اثبات رفتار پیاده‌سازی؛
Control Plane کد Plugin را اجرا یا بررسی نمی‌کند و نمی‌تواند تضمین کند
که Plugin در عمل آنچه را اعلام کرده فراهم می‌کند.

### 9.8 برنامه اجرایی تغییرناپذیر Plugin

PE-04.06 (#845) یک `PluginExecutionPlan` تغییرناپذیر و نسخه‌دار در سطح
Gateway تولید می‌کند. این Plan شامل دو بخش اجرایی مستقل است:

1. فهرست مرتب Pluginهای فعال گروه Gateway.
2. نقشه‌ای با کلید `Route.Key` موجود و یکتای هر Route که مقدار آن یک Plan
   مستقل و کاملاً Materialize‌شده از ServiceRoute Pluginهای همان Route است.
   اگر Route هیچ ServiceRoute Plugin فعالی نداشته باشد، Plan آن خالی است.

قرارداد عمومی این Plan در `Gateway.Abstractions` قرار می‌گیرد و باید
تغییرناپذیری عمیق داشته باشد؛ یعنی Collectionهای تو‌در‌تو و داده
Configuration نیز پس از ساخت قابل تغییر نباشند. نمونه مفهومی C# زیر
صرفاً برای نمایش ساختار است و Schema نهایی Serialization محسوب نمی‌شود:

```csharp
public sealed record PluginExecutionPlan(
    int ContractVersion,
    string GatewayDeploymentId,
    ImmutableArray<PluginExecutionEntry> GatewayPlugins,
    ImmutableDictionary<string, ServiceRoutePluginPlan> ServiceRoutePlans);

public sealed record ServiceRoutePluginPlan(
    string RouteKey,
    ImmutableArray<PluginExecutionEntry> Plugins);

public sealed record PluginExecutionEntry(
    PluginId PluginId,
    string PackageVersion,
    string ContentDigest,
    ImmutablePluginConfiguration Configuration);
```

`GatewayDeploymentId` همان هویت نرمال‌شدهٔ Environment است. این مقدار نمایندهٔ
استقرار Environment-wide است که همهٔ Gateway aggregateها/Nodeهای همان
Environment در آن شریک‌اند. این مقدار هویت Gateway Node، `PublicationId` یا
`SnapshotId` نیست و یک logical Gateway مشترک هم ایجاد نمی‌کند. فیلد برای
هم‌بستگی Execution Plan و Manifest مربوط به Snapshot در یک Namespace
استقرار Environment-wide لازم است.

قرارداد حداقل باید نسخه قرارداد، هویت دقیق Plugin و نسخه Package، مرجع
Digest محتوا و Configuration مؤثر مورد نیاز Runtime را حمل کند. هر Metadata
اجرایی اضافه باید نیاز واقعی Runtime داشته باشد. Plan معتبر و نهایی فقط
Pluginهای فعال را دربر می‌گیرد. Diagnosticهای اعتبارسنجی و خطاهای ساخت
Plan جدا از Plan نهایی برگردانده می‌شوند؛ Plan ناقص یا نامعتبر نباید به‌عنوان
Plan معتبر منتشر شود.

PE-04.06 مالک Resolve کردن Activation، Resolve کردن Configuration مؤثر،
اعتبارسنجی ترتیب، ساخت Plan و قرارداد عمومی Runtime است؛ اما مالک
Serialization مربوط به Snapshot نیست. PE-05.01 (#797) مسئول Serialization
این قرارداد پایدار در قالب Snapshot نسخه‌دار، از جمله Plugin Lock، نمایش
Artifactها، Hashing کانونی و Metadata توزیع است. PE-05 باید قرارداد
PE-04.06 را مصرف کند و نباید معنای Activation یا Ordering آن را دوباره
تعریف کند.

### 9.9 Dispatch مبتنی بر Route و مرز چرخه عمر

`Route.Id` در BitWrite هویت داخلی Control Plane باقی می‌ماند.
`Route.Key` کلید تعریف‌شده توسط کاربر، غیرقابل‌تهی و در کل استقرار Gateway
یکتا است. مقدار موجود `Route.Key` باید مستقیماً در `FileRoute.Key` تولیدشده
برای Ocelot قرار گیرد؛ نباید کلید جایگزینی از `Route.Id` یا از ترکیب
Path/Method/Host ساخته شود.

پس از انتخاب Route توسط Ocelot، Runtime از `DownstreamRoute.Key` همان
درخواست برای Lookup محدود در `ServiceRoutePlans` استفاده می‌کند. معماری
موجود Pipeline در PE-03.05 حفظ می‌شود. هویت Route در Stage زودتر
`PreErrorResponder` در دسترس نیست؛ نخستین Hook موجود و قابل استفاده پس از
مرحله Route Finder در Pipeline تأییدشده Ocelot `20.0.0`، موقعیت
`PreAuthentication` است. این کار نباید Stageهای PE-03.05 را بازطراحی کند.

رفتار Aggregate در Ocelot باید پیش از ادعای Dispatch ایمن در سطح Branch،
با Integration Test اثبات شود. تست‌ها باید نشان دهند هر Branch مقدار
درست و مخصوص خود را در `DownstreamRoute.Key` دارد، فقط Plan همان Route را
انتخاب می‌کند و به اشتباه از Plan Branch دیگر استفاده نمی‌کند. Clone شدن
`HttpContext`، محلی بودن `Items` در Branch و اشتراک `RequestServices` باید
در نظر گرفته شوند. برای انتقال Route identity بین Branchها نباید به
State تغییرپذیر مشترک، State ایستا یا فرض کپی‌شدن `HttpContext.Items`
متکی بود. اگر کلید درست Branch در نقطه Dispatch قابل اثبات نباشد، اجرای
ServiceRoute Plugin برای آن Branch باید Fail-closed شود؛ این رفتار نیز
به تست صریح نیاز دارد.

چرخه عمر Package و انتخاب Plugin برای هر درخواست دو موضوع جدا هستند:

- Installed یعنی Package در Plugin Repository / Control Plane موجود و
  برای انتخاب در Configuration در دسترس است.
- در دسترس بودن Package روی Gateway Node یک واقعیت توزیع/Inventory است و
  به‌تنهایی Plugin را فعال نمی‌کند.
- Plugin فقط وقتی وارد Plan می‌شود که در Scope مربوط به Gateway فعال باشد
  یا حداقل در Plan مؤثر یک Route فعال باشد.
- ServiceRoute Plugin که برای یک یا چند Route فعال است، طبق چرخه عمر
  Runtime به‌عنوان Plugin سطح Process بارگذاری و Initialize می‌شود؛ اما
  Dispatch آن را فقط برای Routeهایی انتخاب می‌کند که در Plan خود دارند.
- Pluginای که در تمام Scopeهای مربوط غیرفعال است، از Plan و Snapshot
  حذف می‌شود و صرفاً به دلیل نصب یا Cache شدن نباید Load یا Execute شود.

Plan پیش از پردازش درخواست ساخته می‌شود. Dispatch در زمان درخواست فقط
Route.Key را Lookup کرده و Entryهای از پیش مرتب‌شده را اجرا می‌کند؛ در
هر درخواست Plan را بازسازی نمی‌کند، Activation را Resolve نمی‌کند،
Configuration را Merge نمی‌کند و Dependency Graph نمی‌سازد. اعمال Snapshot،
جایگزینی اتمیک Plan، تأیید Node و Rollback در محدوده مسئولیت PE-05 باقی
می‌مانند.

------------------------------------------------------------------------

### 9.10 فعال‌سازی Release در Gateway و Request Gate

**تصمیم تأییدشده.** هر درخواستی که یک Gateway Node پردازش می‌کند در تمام طول پردازش از یک Release فعالِ یکسان استفاده می‌کند. این کار با یک **Request Gate** نگهداری‌محور پیش از Pipeline اوکلوت انجام می‌شود، نه با انتخاب Configuration اوکلوت به‌صورت per-request. منبع Configuration اوکلوت و مکانیزم Reload آن جایگزین نمی‌شوند.

یک Release جفت تغییرناپذیر است از:

- Configuration استاندارد اوکلوت که از یک Snapshot تولید شده است.
- همان Plugin Execution Plan منتشرشدهٔ دقیق از همان Snapshot.

Request Gate ورود درخواست‌ها را کنترل می‌کند:

- در عملیات عادی Gate باز است و درخواست‌ها به اوکلوت می‌رسند.
- برای فعال‌سازی یک Release، Gate پذیرش درخواست جدید را متوقف می‌کند. درخواست‌هایی که در حین فعال‌سازی می‌رسند در یک صف **محدود** منتظر می‌مانند.
- درخواست‌هایی که قبلاً تحت Release قبلی پذیرفته شده‌اند به‌طور عادی تمام می‌شوند. Node پیش از تغییر هر State فعال، منتظر Drain شدن آن‌ها می‌ماند.
- Configuration جدید اوکلوت از طریق مکانیزم موجود و پشتیبانی‌شده اعمال می‌شود و Plugin Execution Plan دقیقِ تأییدشده در حالی که Gate بسته است به Runtime اعمال می‌شود.
- Gate فقط پس از تأیید فعال بودن هر دو مؤلفه برای همان Snapshot identity باز می‌شود.
- درخواست‌هایی که پس از آن پذیرفته شوند کاملاً تحت Release جدید اجرا می‌شوند.

هیچ درخواستی نباید با Configuration اوکلوت از یک Snapshot و Plugin Execution Plan از Snapshot دیگر اجرا شود.

**انتظار محدود.** انتظار از نظر زمان و ظرفیت محدود است:

- ظرفیت صف محدود است تا فعال‌سازی حافظهٔ نامحدود مصرف نکند.
- برای درخواست منتظر سیاست Timeout مشخصی وجود دارد.
- درخواستی که از زمان انتظار یا ظرفیت موجود فراتر رود پاسخ شکست صریح می‌گیرد؛ هیچ درخواستی بی‌صدا حذف نمی‌شود.
- انتظار هرگز نامحدود نیست. مقادیر پیش‌فرض، محل Configuration و سیاست پاسخ، جزئیات پیاده‌سازی‌اند و باید در برابر معماری موجود Gateway تصمیم‌گیری شوند.

**Drain.** Gate بین درخواست‌های پذیرفته‌شده پیش از فعال‌سازی، درخواست‌های رسیده در حین فعال‌سازی و درخواست‌های پذیرفته‌شده پس از فعال‌سازی تفاوت می‌گذارد. هیچ State فعال اوکلوت یا Runtime پیش از پایان همهٔ درخواست‌های پذیرفته‌شدهٔ قبلی تغییر نمی‌کند. درخواست‌های طولانی، پاسخ‌های Streaming و اتصال‌های WebSocket نیازمند مدیریت صریح چرخه عمر هستند: Drain معمول HTTP برای WebSocket کافی فرض نمی‌شود و سیاست Drain محدود برای آن‌ها یک نیاز پیاده‌سازی یا جزئیات بازِ صریح است.

**توالی فعال‌سازی.** مجموعهٔ کامل Artifactها تا حد امکان پیش از بستن Gate بازیابی و تأیید می‌شود تا دانلود و اعتبارسنجی ترافیک را قطع نکند. Release بدون درمعرض‌گذاشتن آماده می‌شود، سپس: بستن Gate، Drain، اعمال Configuration اوکلوت، اعمال Plan دقیق، تأیید تعلق هر دو به یک Snapshot identity، ثبت identity فعال جدید، باز کردن Gate و گزارش نتیجه با Diagnostics ساختاریافته. Gate باید پیش از هر تغییر در State فعال بسته شود.

**شکست و Last Known-Good.** اگر فعال‌سازی پس از بستن Gate شکست بخورد، درخواست‌ها به یک State نیمه‌به‌روز وارد نمی‌شوند: Configuration قبلی اوکلوت و Plugin Execution Plan قبلیِ دقیق بازیابی می‌شوند، تأیید می‌شود که هر دو به همان Snapshot قبلی تعلق دارند و Gate فقط پس از تأیید فعال بودن آن Release سازگار باز می‌شود. اگر خودِ بازیابی شکست بخورد، Gate بسته می‌ماند و یک Recovery Failure بحرانی همراه مسیر بازیابی عملیاتی گزارش می‌شود.

**سازگاری با Gate تضمین می‌شود، نه با Swap یک Reference.** انتشار اتمیک یک Reference تغییرناپذیر فقط ثابت می‌کند خوانندگان آن Reference یک مقدار کامل می‌بینند؛ ثابت نمی‌کند که پردازش درخواست اوکلوت و Runtime با هم منتقل می‌شوند. پروتکل Gate، Drain و فعال‌سازی همان چیزی است که مصرف‌کننده‌های واقعی را محافظت می‌کند.

**تأیید مشترک Artifactها.** Gateway Node باید همان قالب معتبر Artifactهای Snapshot را که Control Plane تأیید می‌کند، تأیید کند و دو طرف نباید پیاده‌سازی‌های واگرا از تفسیر و تأیید Artifact داشته باشند. Gateway Node نباید تنها برای بازاستفادهٔ تأیید به Application یا Domain در Control Plane وابسته شود. یک پیاده‌سازی مشترک لازم است و محل و مالکیت بستهٔ آن باید پیش از پیاده‌سازی تأیید شود. گزینه‌های پیشنهادی: یک Reader و Release Verifier محدود و Host-neutral در `Gateway.Abstractions` (که از قبل `PluginExecutionPlan` و `IRuntimePluginCatalog` را در اختیار دارد)، یا یک بستهٔ مشترک اختصاصی Gateway Release. Schema ذخیره‌شدهٔ Snapshot و قرارداد Plan در PE-04.06 در هر دو حالت تغییر نمی‌کنند.

**سیاست پیاده‌سازی‌شدهٔ Gateway (PE-05.05).** Gate دقیقاً پیش از Pipeline اوکلوت نصب می‌شود. مقادیر پیش‌فرض: ظرفیت صف ۱۰۰ درخواست منتظر، Timeout انتظار ۳۰ ثانیه و Timeout Drain شصت ثانیه (`Gateway:Activation:QueueCapacity`، `WaitTimeoutSeconds`، `DrainTimeoutSeconds`). درخواستی که صف پر باشد یا بیش از Timeout منتظر بماند، پاسخ HTTP 503 با `Retry-After: 1` می‌گیرد؛ هیچ درخواستی بی‌صدا حذف نمی‌شود. درخواست‌های طولانی، Streaming و WebSocket Lease خود را برای تمام طول اتصال نگه می‌دارند و هرگز قطع نمی‌شوند: اگر تا پایان Timeout Drain مانع از Drain شوند، فعال‌سازی لغو می‌شود، Gate باز می‌شود و Release قبلی حفظ می‌ماند.

**نقش حفظ‌شدهٔ Node.** Gateway Node همچنان اعلان‌های انتشار را دریافت می‌کند، Artifactهای ذخیره‌شدهٔ Snapshot را بازیابی می‌کند، فایل استاندارد Configuration اوکلوت را تولید یا به‌روزرسانی می‌کند و اوکلوت آن را با مکانیزم پشتیبانی‌شدهٔ خود Reload می‌کند. Runtime بیت‌رایت همان Plugin Execution Plan دقیقِ همان Snapshot فعال را مصرف می‌کند.

**موجودی Plugin.** موجودی محلی Runtime فقط دسترس‌پذیری و سازگاری را اعتبارسنجی می‌کند. هرگز تعیین نمی‌کند کدام Pluginها اجرا شوند: Plan منتشرشده تنها مرجع است و Plan Builder دومی معرفی نمی‌شود.

### 9.11 Publication در سطح Environment و Reconciliation در Gateway

**تصمیم تأییدشده: Release در سطح Environment.** یک Publication دقیقاً یک
Release تغییرناپذیر برای Environment ثبت می‌کند. Publication
تازه‌ایجادشده Latest Publication می‌شود: جدیدترین Publication ایجادشده
در تاریخچه Environment. `CurrentVersion` اشاره‌گر معتبر به Publication
انتخاب‌شده به‌عنوان وضعیت مطلوب جاری Gateway است؛ پس از Rollback
می‌تواند به Publication تاریخی قدیمی‌تری ارجاع دهد که Latest Publication
نیست. یک Release جفت Configuration اوکلوت و Plugin Execution Plan دقیق
یک Snapshot است. تمام Gateway Nodeهای آن Environment باید به Publication
مورد ارجاع `CurrentVersion` همگرا شوند. محدوده Publication خود
Environment است، نه مجموعه Node انتخاب‌شده دستی. `TargetGatewayIds`
نباید محدوده Activation عملیاتی را تعریف یا محدود کند. Gateway Nodeها
به‌صورت مستقل Provision یا Restart می‌شوند و در صورت Offline بودن پس از
اتصال مجدد همگرا می‌شوند. Node تازه‌شروع‌شده یا متصل‌شده
`PublicationId` را از `CurrentVersion` همان Environment بازیابی و فعال
می‌کند. Provisioning و Autoscaling مختص Kubernetes به آینده موکول است. انتخاب Release
در سطح Node و Targeting دستی Rollout معرفی نمی‌شود.

**یک Publication برای هر Snapshot در هر Environment.** هویت Snapshot به
Environment محدود است. برای هر `(EnvironmentId, SnapshotId)` حداکثر یک
Publication می‌تواند وجود داشته باشد. این ارتباط دائمی است: همان Snapshot
را نمی‌توان دوباره در همان Environment منتشر کرد و Publication دوم نیازمند
هویت Snapshot جدید است. یکتایی به‌صورت اتمیک در مرز Persistence در
Application/Domain، از جمله در تلاش‌های هم‌زمان Publication، اعمال می‌شود؛
بررسی خواندن‌پیش‌از‌نوشتن یا بررسی فقط در UI کافی نیست. انتشار Snapshot
معادل در Environment دیگر مجاز است زیرا کلید یکتایی شامل Environment است.
این قید یک هویت Release جداگانه معرفی نمی‌کند.

**یکتایی در برابر Retention حفظ می‌شود.** حذف یا انقضای Artifactهای
Snapshot تاریخی، جزئیات Publication یا داده‌های Rollback نباید اجازه دهد
همان `(EnvironmentId, SnapshotId)` دوباره در همان Environment منتشر شود.
پیاده‌سازی باید اطلاعات یکتایی پایدار کافی—مانند یک Uniqueness Record
نگهداری‌شده یا مکانیزم معادل—را حتی هنگام حذف سایر داده‌های تاریخی تحت
Retention حفظ کند. نگهداری همهٔ Artifactهای تاریخی برای همیشه لازم نیست؛
واقعیت پایدار و هویت لازم برای اعمال و Resolve یکتایی باید باقی بماند.
معماری طراحی Storage مشخصی را برای این اطلاعات یکتایی تجویز نمی‌کند.

**Rollback استثنای یکتایی نیست.** Rollback تاریخی باید Publication موجود و
معتبری برای همان Environment و Snapshot را هدف بگیرد. Snapshotی که هرگز در
آن Environment منتشر نشده است هدف معتبر Rollback نیست و Rollback هرگز
نخستین Publication را ایجاد نمی‌کند. `CurrentVersion` به Publication تاریخی
انتخاب‌شده ارجاع می‌دهد و Publication تکراری ایجاد نمی‌شود. تاریخچه عملیات
Rollback در صورت نیاز مستقل از رکورد تغییرناپذیر Publication ثبت می‌شود.

**Latest Publication با CurrentVersion یکی نیست.** Latest Publication یعنی
جدیدترین Publication ایجادشده در تاریخچه Environment. `CurrentVersion`
یعنی Publication انتخاب‌شده به‌عنوان وضعیت مطلوب Gateway. پس از Rollback،
`CurrentVersion` می‌تواند به Publication قدیمی‌تری ارجاع دهد در حالی که
Latest Publication جدیدتر همچنان وجود دارد. Reconciliation و هر مسیر
Activation از `CurrentVersion` تبعیت می‌کنند؛ هیچ‌کدام نباید جدیدترین
Publication از نظر زمانی را انتخاب کنند.

**Publication و Activation دو مسئله جدا هستند.** `Published` یعنی رکورد
دقیق Publication، Release تغییرناپذیر و ارجاع `CurrentVersion` سطح
Environment به‌صورت پایدار ثبت شده‌اند. Activation فرایند مستقل هر Node
برای بازیابی، تأیید و اعمال همان Release است. Offline بودن Node یا شکست
Activation، یک Publication موفق را به Failed تبدیل نمی‌کند. سلامت و پیشرفت
Activation مستقل از وضعیت Publication قابل مشاهده است. تکمیل Publication
به Online یا Healthy بودن همهٔ Gateway Nodeها وابسته نیست.

**مکانیزم‌های همگرایی.** یک Gateway Node از سه مکانیزم مکمل همگرا می‌شود:

1.  **Startup Recovery:** خواندن `CurrentVersion` معتبر Environment،
    Resolve کردن `PublicationId` دقیق آن و بارگذاری Release همان
    Publication. جدیدترین Publication از نظر زمانی انتخاب نمی‌شود.
2.  **Pub/Sub Notification:** یک Wake-up کم‌تأخیر که Node در حال اجرا را
    وادار می‌کند Publication جاری را از `CurrentVersion` Resolve کند.
    این مکانیزم یک اشاره‌گر است، نه منبع پایدار حقیقت.
3.  **Reconciliation دوره‌ای:** فرایند پس‌زمینه‌ای که Publication و Release
    فعال را با Publication مورد ارجاع `CurrentVersion` مقایسه می‌کند و در
    صورت تفاوت، Activation را آغاز می‌کند.

این قواعد الزامی‌اند:

-   Startup Recovery، پردازش Pub/Sub Notification و Reconciliation
    دوره‌ای باید همان `PublicationId` دقیق را از `CurrentVersion`
    بخوانند. هیچ‌کدام نباید هویت Publication را فقط از نسخهٔ Snapshot
    استنتاج کند یا جدیدترین Publication از نظر زمانی را انتخاب کند.
-   Notification گم‌شده، تأخیری، تکراری یا با ترتیب نادرست نباید از
    همگرایی نهایی جلوگیری کند.
-   Notification نباید باعث شود Node به‌طور دائمی Release منسوخ را اعمال
    کند؛ Payload Notification هرگز نباید بر `CurrentVersion` معتبر غلبه
    کند و Reconciliation به Publication مورد ارجاع آن اشاره‌گر همگرا
    می‌شود، حتی اگر Publication تاریخی باشد.
-   Startup Recovery، پردازش Notification و Reconciliation دوره‌ای تا حد
    امکان از یک مسیر Activation مشترک و Concurrency-safe استفاده می‌کنند.
-   Triggerهای هم‌زمان نباید Activationهای هم‌پوشان یا ناایمن ایجاد کنند.
-   اگر Release مورد نظر از قبل فعال است، Reconciliation یک No-op است.
-   اگر Redis موقتاً در دسترس نباشد، Node آخرین Release فعالِ
    Last Known-Good را حفظ و بعداً Retry می‌کند.
-   اگر Activation شکست بخورد، Node Release فعال قبلی را حفظ می‌کند، شکست
    را گزارش می‌کند و طبق سیاست Retry تعریف‌شده دوباره تلاش می‌کند.
-   تضمین‌های Request Gate، Drain، Apply، Acknowledge و Activation اتمیک
    در §9.10 بدون تغییر باقی می‌مانند.
-   هیچ معماری Activation دوم یا Pipeline موازی معرفی نمی‌شود.

**عدم وجود Preflight مسدودکنندهٔ Inventory زنده.** اعتبارسنجی Snapshot،
Package و Configuration در Control Plane و پیش از Publication انجام
می‌شود. اعتبارسنجی واقعی سازگاری Runtime و Activation در هر Gateway و در
زمان Activation انجام می‌شود. Inventory زندهٔ Gateway می‌تواند به‌صورت
Advisory/Observability ارائه شود، اما هرگز فاز مسدودکنندهٔ Publication نیست
و Publication منتظر Online شدن Nodeها نمی‌ماند.

**هویت و پایداری CurrentVersion.** اشاره‌گر `CurrentVersion` محیط، State
معتبر است، نه یک ورودی Cache موقت. باید ارجاع مستقیم `PublicationId` را
ذخیره کند و Publication دقیق را شناسایی کند، نه صرفاً نسخهٔ Snapshot را.
رکورد Publication باید ارتباط `EnvironmentId` و `SnapshotId` خود را حفظ
کند. قید یکتایی دائمی `(EnvironmentId, SnapshotId) -> PublicationId` برای
پذیرش Publication الزامی می‌ماند، اما مکانیزم عادی هویت `CurrentVersion`
نیست و نباید برای بازیابی Publication جاری هنگام Activation لازم باشد.
نسخهٔ Snapshot هرگز جایگزین `SnapshotId` یا `PublicationId` نمی‌شود مگر
مدل دامنه صریحاً معادل بودن را تضمین کند؛ مدل فعلی چنین تضمینی ندارد.
`ReleaseId` یا لایهٔ واسط هویت اضافه معرفی نمی‌شود. اشاره‌گر نباید TTL یا
Expiration داشته باشد. Retention آن از Retention Snapshotهای تاریخی و
Retention مربوط به Rollback مستقل است. خود معماری Durability یا رفتار
Eviction در Redis را تضمین نمی‌کند: استقرار باید مفروضات Persistence،
Eviction و Backup/Restore لازم برای در دسترس ماندن این اشاره‌گر را صریحاً
تعیین و مستند کند.

**مهاجرت از CurrentVersion فقط‌نسخه.** پیاده‌سازی فعلی فقط نسخهٔ خام
Snapshot را ذخیره می‌کند؛ بنابراین PE-05.06 باید
`ocelot:runtime:current:{env}` را به ارجاع مستقیم `PublicationId` مهاجرت
دهد. مهاجرت باید از رکوردهای مرجع استفاده کند که Environment و هویت
Snapshot قدیمی را به Publication مورد نظر مرتبط می‌کنند. نباید نسخهٔ
Snapshot را با `SnapshotId` یا `PublicationId` یکی بگیرد و نباید جدیدترین
Publication را به‌عنوان حدس انتخاب کند. اگر Publication معتبر و یکتا قابل
اثبات نیست، مهاجرت باید Fail Closed باشد یا نیازمند حل صریح اپراتور شود،
نه اینکه Activation حالت مبهم را مجاز کند. پس از مهاجرت، Startup
Recovery، پردازش Pub/Sub و Reconciliation دوره‌ای همان `PublicationId`
دقیق را از `CurrentVersion` می‌خوانند.

**قابلیت اطمینان و همبستگی نتیجهٔ Activation.** نتیجهٔ Activation یک
Gateway باید به‌صورت قابل‌اعتماد پردازش شود؛ خواندن یا Claim کردن یک نتیجه
نباید آن را به‌طور جبران‌ناپذیر از بین ببرد اگر Worker پیش از تکمیل پردازش
Crash کند، از جمله نتایجی که در یک Batch خوانده می‌شوند. هیچ نتیجه‌ای نباید
پیش از تکمیل موفق پردازش از State پردازش پایدار حذف شود. پردازش از Retry
ایمن پشتیبانی می‌کند و Idempotent است. هر نتیجه با Environment، Snapshot،
Publication و Gateway Node دقیق همبسته می‌شود. `PublicationId` باید در هر
مسیر Activation منتقل شود یا به‌طور قابل‌اعتماد Resolve شود؛ نسخهٔ Snapshot
به‌تنهایی کافی نیست. قید یکتایی از انتشار دوبارهٔ یک Snapshot در یک
Environment جلوگیری می‌کند، اما نسخهٔ Snapshot را به شناسهٔ Publication
تبدیل نمی‌کند. وضعیت Activation در Gateway از وضعیت Publication جدا
می‌ماند. ابتدا Semantics تحویل مورد نیاز تعریف می‌شود؛ مکانیزم مشخصی مانند
Redis Streams تجویز نمی‌شود مگر آنکه پیاده‌سازی و محدودیت‌های معماری آن را
توجیه کنند.

**یادداشت وضعیت فعلی پیاده‌سازی.** تا `f89da96`، ساخت Publication فقط
Publication در وضعیت Pending برای همان Snapshot را رد می‌کند و ایندکس
سراسری Publication را اسکن می‌کند؛ یکتایی یک Publication برای هر
`(Environment, Snapshot)` را به‌صورت اتمیک اعمال نمی‌کند و رکوردهای
ذخیره‌شدهٔ Publication شامل Environment یا `SnapshotId` صریح نیستند و فقط
`SnapshotVersion` را حمل می‌کنند. `ocelot:runtime:current:{env}` با TTL
هفت‌روزه و فقط نسخهٔ خام Snapshot نوشته می‌شود؛ بنابراین مهاجرت
فقط‌نسخه به `PublicationId` بالا الزامی است. Payload مربوط به Pub/Sub
شامل `PublicationId` است اما Node آن را نادیده می‌گیرد؛ نتایج Activation
شامل Gateway ID و نسخهٔ Snapshot هستند اما `PublicationId` ندارند و پیش از
پردازش Trim می‌شوند. شکست Activation یک Gateway می‌تواند Publication را
Failed کند. این رفتارها با این بخش تناقض دارند و کار باقی‌ماندهٔ Backlog
PE-05.06 هستند؛ این سند ادعا نمی‌کند که آن‌ها پیاده‌سازی شده‌اند.

------------------------------------------------------------------------

## 10. جریان کلی چرخه عمر

جریان مفهومی مدیریت Plugin به این صورت است:

1.  **Development:** توسعه‌دهنده Plugin را با استفاده از SDK توسعه می‌دهد.
2.  **Package:** کد اجرایی، Manifest، Schema و وابستگی‌ها در قالب Package
    آماده می‌شوند.
3.  **Publish:** Package نسخه‌دار در Plugin Repository منتشر می‌شود.
4.  **Install:** نسخه مورد نظر در محیط BitWrite برای استفاده در دسترس
    قرار می‌گیرد.
5.  **Configure:** مدیر سیستم Plugin را در محدوده مجاز آن پیکربندی
    می‌کند.
6.  **Validate:** Schema، سازگاری و قواعد Configuration بررسی می‌شوند.
7.  **Snapshot:** وضعیت مؤثر و فقط Pluginهای فعال در Snapshot ثبت
    می‌شوند.
8.  **Publish Snapshot:** Release تغییرناپذیر به‌عنوان Publication جدید
    ثبت می‌شود، Latest Publication می‌شود و `PublicationId` آن در
    `CurrentVersion` انتخاب می‌شود.
9.  **Runtime Deployment:** هر Gateway Node در آن Environment به‌صورت
    مستقل Packageهای دقیق مورد نیاز آن Release را از طریق Startup
    Recovery، Notification و Reconciliation دوره‌ای دریافت، بررسی و
    بارگذاری می‌کند.
10. **Rollback:** در صورت نیاز، `CurrentVersion` به Publication موجود و
    معتبر برای Snapshot قبلی ارجاع می‌دهد. Snapshot منتشرنشده هدف معتبر
    نیست. Publication جدید یا تکراری ایجاد نمی‌شود. Publication
    انتخاب‌شده جاری می‌شود حتی اگر Latest Publication جدیدتری وجود داشته
    باشد و هر Gateway Node از طریق همان مسیر Activation همگرا می‌شود.

Publication و Activation دو مسئله جدا هستند: Publication وقتی کامل می‌شود
که Release و ارجاع `CurrentVersion` به‌صورت پایدار ثبت شوند؛ Gateway
Nodeها مستقل همگرا می‌شوند. تغییر بعدی `CurrentVersion` تاریخچهٔ
تغییرناپذیر Publication را تغییر نمی‌دهد. نصب Package و انتشار Snapshot
نیز دو عملیات مستقل‌اند. انتشار یک Package جدید به‌تنهایی به معنی فعال
شدن آن در Gateway نیست.

------------------------------------------------------------------------

## 11. مثال end-to-end: Plugin به نام log-elk

فرض کنیم توسعه‌دهنده Pluginای با شناسه `log-elk` و نسخه `1.0.0` تولید
کرده است.

### 11.1 توسعه و انتشار

Package شامل موارد زیر است:

-   Assemblyهای Runtime
-   Manifest با شناسه و نسخه Plugin
-   Configuration Schema برای تنظیمات اتصال و Logging
-   وابستگی‌های مورد نیاز

Package در Plugin Repository منتشر می‌شود.

### 11.2 نصب

مدیر سیستم نسخه `1.0.0` را نصب می‌کند.

در این لحظه:

-   Plugin در Dashboard قابل انتخاب است.
-   هنوز فعال نیست.
-   هیچ تغییری در Gateway Runtime رخ نمی‌دهد.
-   Plugin در Snapshot قرار نمی‌گیرد.

### 11.3 فعال‌سازی

مدیر سیستم Plugin را در تنظیمات Gateway فعال و Configuration آن را ثبت
می‌کند.

پس از اعتبارسنجی، Publication جدیدی ایجاد می‌شود و Latest Publication همان
Environment می‌شود و `PublicationId` آن به‌عنوان `CurrentVersion` انتخاب
می‌شود. Snapshot شامل شناسه Plugin، نسخه `1.0.0`، Hash دقیق Package
و Configuration مؤثر است؛ اما فایل DLL را در خود نگه نمی‌دارد.

### 11.4 اجرا

هر Gateway Node در Environment به‌صورت مستقل Release را دریافت می‌کند،
Package را از Repository یا منبع توزیع بازیابی می‌کند، Hash را بررسی
می‌کند و سپس Plugin را در Runtime Host بارگذاری و راه‌اندازی می‌کند.

تمام Nodeهای همان Environment باید همان نسخه و Hash را اجرا کنند.

### 11.5 غیرفعال‌سازی

اگر مدیر سیستم `log-elk` را غیرفعال کند، Snapshot جدید دیگر آن را در
فهرست Pluginهای فعال ندارد.

با اعمال Snapshot جدید، Plugin نباید در وضعیت اجرایی مورد انتظار حضور
داشته باشد. با این حال Package می‌تواند نصب‌شده باقی بماند تا در آینده
دوباره فعال شود.

### 11.6 حذف Package

اگر مدیر سیستم بخواهد Package را حذف کند، ابتدا باید مطمئن شود هیچ Draft
یا Configuration جاری به آن وابسته نیست و Snapshot جدیدی بدون آن منتشر
شده است.

اگر Snapshot تاریخی قابل Rollback هنوز به نسخه `1.0.0` ارجاع می‌دهد،
Package باید حفظ شود. پس از پایان Retention تمام Snapshotهای ارجاع‌دهنده،
Package قابل حذف است.

------------------------------------------------------------------------

## 12. تصمیم‌های معماری تثبیت‌شده

موارد زیر تصمیم‌های تأییدشده در مباحث معماری هستند و مبنای طراحی‌های بعدی
محسوب می‌شوند.

  -----------------------------------------------------------------------
  موضوع                               تصمیم
  ----------------------------------- -----------------------------------
  واحد اصلی معماری                    Plugin، نه Capability

  بسته‌بندی                            Plugin یک Package مستقل و قابل نصب
                                      است

  محتوای بسته                         Runtime Implementation، Manifest،
                                      Schema و وابستگی‌ها

  اجرای کد                            درون فرایند Gateway و بر مبنای
                                      Pluginهای مورد اعتماد

  توسعه مستقل                         نصب/به‌روزرسانی Plugin نباید به
                                      Build مجدد Gateway Host نیاز داشته
                                      باشد

  گروه‌بندی                            هر Plugin دقیقاً یکی از دو گروه
                                      Gateway یا ServiceRoute را دارد

  محل تنظیم Gateway Plugin            تنظیمات مشترک Gateway در سطح Environment

  محل تنظیم Service/Route Plugin      تنظیمات Service یا Route

  Activation در Gateway                 ریشه Gateway؛ در نبود Binding صریح
                                      وضعیت پیش‌فرض Disabled است

  سلسله‌مراتب Activation در ServiceRoute  `Gateway → Service → Route`؛
                                      نزدیک‌ترین وضعیت صریح تعیین‌کننده است

  Configuration در ServiceRoute       در نبود Configuration محلی Route،
                                      از Configuration سطح Service استفاده می‌شود

  اولویت Route                        Configuration سطح Route،
                                      Configuration سطح Service را به‌طور
                                      کامل جایگزین می‌کند

  استقلال Configuration               منبع Configuration از وضعیت
                                      Activation مستقل است

  اعتبارسنجی                          Configuration هنگام ذخیره
                                      اعتبارسنجی می‌شود، حتی اگر Plugin
                                      غیرفعال باشد

  نصب در برابر فعال‌سازی               نصب به‌تنهایی باعث فعال‌سازی یا اجرای
                                      Plugin نمی‌شود

  محتوای Snapshot                     فقط Pluginهای فعال

  باینری Package                      در Repository، نه داخل Snapshot

  هویت Package در Snapshot            نسخه دقیق به همراه Hash محتوای
                                      Package

  یکسانی Nodeها                       تمام Nodeهای یک Gateway باید
                                      Pluginهای فعال و محتوای دقیق یکسان
                                      داشته باشند

  حذف Package                         تا زمانی که Draft یا Snapshot
                                      نگهداری‌شده به آن وابسته است، ممنوع

  Rollback                            Publication موجود و معتبر همان
                                      Environment و Snapshot را هدف می‌گیرد؛
                                      نیازمند حفظ Packageهای مورد ارجاع آن
                                      است

  اجزای اجرایی داخلی Plugin           Middleware، Handler و سرویس‌ها تحت
                                      مالکیت و ترکیب داخلی Plugin هستند؛
                                      واحد مستقل Capability لازم نیست

  ترتیب Middlewareهای داخلی          توسط Plugin مالک آن‌ها تعیین می‌شود

  ترتیب بین Pluginها                  ترتیب Gateway و ServiceRoute مستقل
                                      است؛ یک ترتیب مشترک ServiceRoute در
                                      سطح Control Plane نگهداری می‌شود

  Plugin Execution Plan               یک Plan تغییرناپذیر در سطح Gateway؛
                                      فهرست مرتب Gateway Plugins و نقشه
                                      Planهای مستقل مبتنی بر Route.Key

  هویت Route                           استفاده از Route.Key موجود، اجباری
                                      و یکتا؛ Route.Id هویت داخلی BitWrite

  قرارداد Execution Plan              قرارداد Immutable و Versioned در
                                      Gateway.Abstractions؛ Serialization
                                      در مسئولیت PE-05.01 است

  اجرای ServiceRoute                  Runtime بر اساس وضعیت مؤثر
                                      Service/Route، Pluginهای هر درخواست
                                      را به‌صورت شرطی انتخاب و اجرا می‌کند

  اعلان‌های اجرایی Manifest           `Provides` و `Requires` عمومی، بدون
                                      وابستگی Hard-code به شناسه Plugin دیگر

  اعتبارسنجی ترتیب                    هر Plugin فعال دقیقاً یک‌بار در فهرست
                                      مربوط؛ ورودی تکراری یا ناشناخته خطاست؛
                                      Plugin غیرفعال شناخته‌شده Filter می‌شود

  قاعده Provides / Requires           برای هر Fact موردنیاز در هر Plan دقیقاً
                                      یک فراهم‌کننده فعال و واجد شرایط؛ نبود
                                      یا تعدد فراهم‌کننده خطاست؛ فراهم‌کننده
                                      باید پیش از مصرف‌کننده اجرا شود

  Ocelot Configuration                `ocelot.json` باید استاندارد و
                                      مستقل از Metadata اختصاصی Plugin
                                      باقی بماند
  Request-level release consistency   یک Release فعالِ یکسان برای هر
                                      درخواست، با یک Request Gate پیش از
                                      Pipeline اوکلوت؛ بدون انتخاب
                                      Configuration اوکلوت به‌صورت per-request

  Ocelot configuration source         بدون تغییر: Node فایل استاندارد
                                      اوکلوت را می‌نویسد و اوکلوت آن را با
                                      مکانیزم پشتیبانی‌شدهٔ خود Reload
                                      می‌کند

  Activation waiting policy           صف محدود و Timeout مشخص؛ درخواست
                                      مازاد شکست صریح می‌گیرد و هرگز
                                      بی‌صدا حذف نمی‌شود

  In-flight request draining          تغییر State فعال فقط پس از پایان
                                      درخواست‌های پذیرفته‌شدهٔ قبلی؛ چرخه
                                      عمر WebSocket و Streaming نیازمند
                                      مدیریت صریح است

  Last Known-Good on failure          بازیابی Configuration قبلی اوکلوت و
                                      همان Plan قبلی، تأیید همان Snapshot
                                      قبلی و سپس باز کردن Gate؛ شکست در
                                      بازیابی Gate را بسته نگه می‌دارد

  Shared artifact verification        یک پیاده‌سازی مشترک بین Control
                                      Plane و Gateway Node؛ Node به
                                      Application یا Domain در Control Plane
                                      وابسته نمی‌شود؛ محل دقیق بسته نیازمند
                                      تأیید است

  Gateway Plugin inventory            فقط دسترس‌پذیری و سازگاری محلی را
                                      اعتبارسنجی می‌کند و هرگز جای Plan
                                      منتشرشده را نمی‌گیرد

  Snapshot publication uniqueness     حداکثر یک Publication برای هر
                                      (Environment, Snapshot)، با اعمال
                                      اتمیک در Persistence و حفظ آن در برابر
                                      Retention تاریخی؛ Publication جدید
                                      نیازمند Snapshot جدید است

  Environment-wide publication        یک Release تغییرناپذیر برای هر
                                      Environment؛ همه Gateway Nodeها به
                                      Publication مورد ارجاع CurrentVersion
                                      همگرا می‌شوند

  Latest vs. current Publication      Latest جدیدترین Publication
                                      ایجادشده است؛ CurrentVersion
                                      Publication مطلوب انتخاب‌شده است و
                                      پس از Rollback می‌تواند تاریخی باشد

  Publication vs. activation          Publication رکورد دقیق Publication و
                                      CurrentVersion را ثبت می‌کند؛
                                      Activation مستقل هر Node است و
                                      Publication موفق را Failed نمی‌کند

  Gateway convergence                 Startup Recovery، Pub/Sub
                                      Notification و Reconciliation
                                      دوره‌ای همان PublicationId را از
                                      CurrentVersion Resolve می‌کنند و از
                                      یک مسیر Activation ایمن استفاده
                                      می‌کنند

  CurrentVersion persistence          ارجاع مستقیم PublicationId بدون TTL
                                      که Publication دقیق را شناسایی
                                      می‌کند، پس از Rollback می‌تواند
                                      تاریخی باشد و از داده‌های فقط‌نسخه
                                      Resolve نمی‌شود

  Activation result correlation       Environment، Snapshot، Publication و
                                      Gateway دقیق؛ پردازش قابل‌اعتماد،
                                      Retryپذیر و Idempotent هرگز فقط بر
                                      نسخه تکیه نمی‌کند

  Gateway inventory visibility        فقط Advisory/Observability؛ هرگز
                                      پیش‌نیاز مسدودکننده Publication نیست
  -----------------------------------------------------------------------

------------------------------------------------------------------------

## 13. موضوعات باز برای طراحی فنی

موارد زیر با اصول معماری تعارض ندارند، اما هنوز نباید بدون بررسی به‌عنوان
تصمیم نهایی تلقی شوند.

### 13.1 قرارداد Plugin SDK

-   Interfaceها و Extension Pointهای رسمی Plugin
-   قرارداد ثبت سرویس‌ها
-   قرارداد معرفی Middleware و Handler
-   دسترسی Plugin به Configuration و سرویس‌های Host
-   سازگاری نسخه SDK و Runtime

### 13.2 قالب Package و Manifest

-   قالب نهایی Package
-   ساختار فایل‌ها و نقطه ورود Plugin
-   Schema دقیق Manifest
-   سیاست Versioning
-   مدل وابستگی Pluginها و حل تعارض نسخه‌ها

### 13.3 بارگذاری Assembly

-   سیاست دقیق `AssemblyLoadContext`
-   مدیریت وابستگی‌های مشترک و متعارض
-   جلوگیری از بارگذاری تکراری یا ناسازگار
-   رفتار Unload و محدودیت‌های واقعی آن در .NET

### 13.4 Pipeline و ترتیب اجرا

قواعد سطح بالای زیر تأیید شده‌اند: توسعه‌دهنده ترتیب Middlewareهای داخلی
Plugin خود را تعیین می‌کند؛ مدیر سیستم ترتیب بین Pluginها را در Dashboard
کنترل Plane انتخاب می‌کند؛ Control Plane این ترتیب را با توجه به اعلان‌های
عمومی `Provides` و `Requires` در Manifest اعتبارسنجی می‌کند؛ و Runtime
برنامه اجرایی اعتبارسنجی‌شده را اعمال می‌کند. انتخاب ServiceRoute Pluginها
نیز بر اساس وضعیت مؤثر Service/Route به‌صورت شرطی انجام می‌شود.

جزئیات پیاده‌سازی زیر برای PE-04.06 همچنان نیازمند نهایی‌سازی هستند:

-   Schema دقیق Manifest و واژگان استاندارد `Provides` و `Requires`، از
    جمله قواعد رسمی تطبیق Requirement با Fact اعلام‌شده. سیاست تعداد
    فراهم‌کنندگان و ترتیب اجرای آن‌ها قطعی است.
-   کدهای Diagnostic پایدار و جزئیات Payload خطاهای Missing، Ambiguous،
    Duplicate، Unknown و Out-of-order.
-   نام نهایی Typeهای عمومی C# و نمایش تغییرناپذیر مقدار Configuration در
    `Gateway.Abstractions`.
-   اثبات Ocelot Aggregate با Integration Test که هر Branch مقدار صحیح
    `DownstreamRoute.Key` خود را در Hook انتخاب‌شده ارائه می‌کند.

تصمیم‌های تأییدشده‌ای که نباید دوباره باز شوند عبارت‌اند از: استقلال دو
بخش Gateway و ServiceRoute؛ نگهداری ترتیب Gateway در تنظیمات مشترک Gateway در سطح Environment؛
نگهداری یک ترتیب مشترک ServiceRoute در سطح Control Plane؛ حضور دقیقاً یک‌باره
هر Plugin فعال در فهرست ترتیب مربوط؛ شکست اعتبارسنجی برای ورودی تکراری یا
ناشناخته؛ حذف Pluginهای شناخته‌شده اما غیرفعال از Plan مؤثر؛ وجود دقیقاً یک
فراهم‌کننده فعال و واجد شرایط برای هر Fact موردنیاز در هر Plan مستقل؛ شکست
اعتبارسنجی در صورت نبود یا تعدد فراهم‌کننده؛ اجرای فراهم‌کننده پیش از
مصرف‌کننده؛ Activation برای Gateway Plugin فقط در ریشه Gateway و برای
ServiceRoute Plugin در زنجیره `Gateway → Service → Route`؛ استفاده از
`Route.Key` موجود؛ و
تعریف قرارداد Immutable و Versioned در `Gateway.Abstractions`.

### 13.5 اعمال Snapshot

قرارداد Immutable مربوط به Plugin Execution Plan در PE-04.06 و در
`Gateway.Abstractions` تعریف می‌شود. PE-05.01 مالک Serialization آن در
Snapshot، نسخه‌بندی Schema، Plugin Lock و نمایش Artifactها، Hashing کانونی
و قالب توزیع است. کار PE-05 باید قرارداد پایدار Plan را مصرف کند و معنای
آن را دوباره تعریف نکند.

-   تحویل پایدار، Claim، Retry و Idempotency برای نتایج Activation، مشروط
    به §9.11
-   بازهٔ Reconciliation دوره‌ای، Backoff و Jitter
-   رفتار در صورت در دسترس نبودن Repository
-   Cache و بازیابی Package
-   رفتار در صورت شکست بارگذاری یک Plugin
-   سیاست Rollback و بازگشت به آخرین وضعیت سالم
-   نیاز یا عدم نیاز به Restart برای اعمال تغییرات

### 13.6 امنیت و اعتماد

-   سیاست منابع مورد اعتماد
-   امضای Package و اعتبارسنجی امضا
-   کنترل Hash و زنجیره تأمین Package
-   مجوزهای دسترسی Plugin به امکانات Host
-   ثبت رخدادها و ممیزی عملیات نصب و انتشار

### 13.7 Retention و حذف

-   سیاست نگهداری Snapshotهای تاریخی
-   سیاست نگهداری نسخه‌های Package
-   حذف نسخه‌های بلااستفاده
-   تشخیص ارجاع‌های باقی‌مانده از Draftها و Snapshotها
-   اطلاعات یکتایی پایدار برای `(EnvironmentId, SnapshotId)` که در برابر
    Retention مربوط به Artifactهای Snapshot، جزئیات Publication و داده‌های
    Rollback دوام می‌آورد؛ حذف داده‌های تاریخی نباید انتشار دوبارهٔ همان
    Snapshot در همان Environment را ممکن کند.
-   مفروضات عملیاتی اشاره‌گر بدون انقضای `CurrentVersion`، مستقل از
    Retention تاریخی Snapshot و Package

### 13.8 Request Context و هماهنگی Pluginها

اگر Pluginها به اطلاعات مشترک مربوط به درخواست ورودی نیاز داشته باشند،
قرارداد Request Context باید جداگانه طراحی شود. این طراحی باید عمومی و
مستقل از نمونه‌هایی مانند Consumer یا Rate Limiting باشد و رفتار Ocelot
20 در پردازش موازی را پوشش دهد.

------------------------------------------------------------------------

## 14. راهنمای استفاده از این سند

این سند مرجع تصمیم‌های بنیادین معماری Plugin Ecosystem است. طراحی جزئیات
فنی، مدل داده، APIها، UI و پیاده‌سازی باید با اصول تثبیت‌شده آن سازگار
باشد.

هر تغییری که یکی از تصمیم‌های تثبیت‌شده را تغییر دهد، باید به‌عنوان تغییر
معماری مطرح و پیش از پیاده‌سازی تأیید شود.

موارد بخش «موضوعات باز برای طراحی فنی» باید در مراحل بعدی به‌صورت
مسئله‌های مستقل بررسی شوند. وجود آن‌ها به معنی مجاز بودن انتخاب خودسرانه
یک راه‌حل در پیاده‌سازی نیست.

**اصل نهایی:** BitWrite باید Plugin را به‌عنوان یک واحد مستقل توسعه،
بسته‌بندی، نصب، پیکربندی، انتشار و اجرا مدیریت کند؛ Snapshot فقط وضعیت
اجرایی فعال را توصیف کند و Plugin Repository مسئول نگهداری و توزیع کد
اجرایی باشد.


## هویت Gateway Aggregate و همگرایی در سطح Environment

### هویت Aggregate و Node

- هر Ocelot Gateway Node که به‌صورت مستقل اجرا یا Provision می‌شود، در Control Plane یک رکورد مستقل از Aggregate Root نوع Gateway دارد. چند Node در یک Environment به معنی چند Gateway aggregate مستقل است.
- هر رکورد دارای GatewayId یکتا و پایدار، Environment صریح و NodeName است. GatewayId هویت همان Gateway aggregate/Node است و بین چند Node مشترک نیست.
- یک Node مشخص در Restartهای Process همان GatewayId را حفظ می‌کند. Node جدید یا جایگزین‌شده GatewayId جدید دریافت می‌کند.
- NodeName باید در محدوده Environment یکتا باشد.
- SessionId و Fencing Token هویت Session جاری Process هستند و با Restart یا ثبت‌نام مجدد تغییر می‌کنند؛ هویت پایدار Node نیستند.
- شناسه پایدار دوم با نام GatewayNodeId یا NodeId وجود ندارد. Registration، Session، Heartbeat، Fencing و Inventory مستقیماً با GatewayId محدوده‌بندی می‌شوند.

### وضعیت مطلوب مشترک و Publication در سطح Environment

- رکوردهای Gateway هویت مستقل Nodeها هستند، نه مقصدهای مستقل برای تنظیمات مطلوب.
- تمام Gateway Nodeهای فعال یک Environment باید از نظر Configuration مؤثر Ocelot، Activation و Configuration مربوط به Gateway Pluginها، نسخه و محتوای دقیق Pluginها و Plugin Execution Plan کاملاً یکسان باشند.
- هیچ Override مستقلی برای تنظیمات Ocelot، تنظیمات Plugin، Activation یا Publication در سطح یک Node مجاز نیست.
- Snapshot باید از یک وضعیت مطلوب مشترک و قطعی در سطح Environment ساخته شود. انتخاب تصادفی یک Gateway یا انتخاب بی‌صدای تنظیمات یکی از Nodeها ممنوع است. تعارض داده‌های قدیمی ذخیره‌شده در Gatewayها باید باعث توقف Snapshot شود، مگر آنکه مرجع صریح Environment-level آن را حل کند.
- هر Publication متعلق به کل Environment است. تمام Nodeهای فعال موظف‌اند دقیقاً Publication مشخص‌شده در CurrentVersion همان Environment را دریافت، اعتبارسنجی و Apply کنند. Node موقتاً Offline پس از اتصال مجدد و Reconciliation به Publication جاری همگرا می‌شود.
- Publication نباید منتظر Online شدن تمام Nodeها بماند. Inventory جنبه Advisory دارد و نباید مانع Publication شود. پس از Rollback ممکن است CurrentVersion عمداً به Publication قدیمی‌تری اشاره کند؛ همه Nodeها باید همان Pointer جاری را Apply کنند، نه جدیدترین Publication زمانی را.

### چرخه عمر Node و موارد موکول‌شده

- موقتاً در دسترس نبودن Node به معنی حذف آن نیست. رکورد Gateway حفظ می‌شود و همان Node می‌تواند با همان GatewayId و SessionId/Fencing Token جدید دوباره ثبت‌نام کند.
- Decommission کردن عملیاتی صریح است که باید ثبت‌نام و Activation بعدی آن Node را غیرفعال/محصور کند. حذف رکورد در حالی که احتمال اجرای Process وجود دارد، روش معتبر Decommission نیست. سوابق هویتی و ممیزی مطابق Retention حفظ شوند.
- Provisioning خودکار هویت در Kubernetes، تعیین هویت هنگام جایگزینی Pod و رفتار Autoscaling به طراحی بعدی موکول هستند. در PE-06.01 هیچ فرض یا پیاده‌سازی مختص Kubernetes اضافه نشود.
