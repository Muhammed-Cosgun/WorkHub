# Tutarlılık, Olaylar ve Tenant İzolasyonu

Bu doküman [domain modelindeki](README.md) aggregate sınırlarının işlemler, event'ler, yetkilendirme ve ortak PostgreSQL şemasıyla nasıl korunduğunu açıklar. Ürün kararı olmayan konular README'deki “Açık kararlar” bölümündedir.

## Çapraz aggregate işlem akışları

### Organization oluşturma ve ilk Owner Membership

Organization ve Membership ayrı aggregate root'lardır; fakat yeni organizasyonun geçerli olabilmesi için ilk Owner üyeliğiyle birlikte oluşması gerekir. Bu nedenle `CreateOrganization` tek bir uygulama use case'i olarak:

1. İsteği yapan global User'ı doğrular.
2. Organization root'unu oluşturur.
3. Aynı Organization/User için `Owner` Membership oluşturur.
4. Her iki değişikliği tek transaction içinde commit eder.

Herhangi bir adım başarısızsa ikisi de kalıcı hale gelmemelidir. Organization ve ilk Membership aynı transaction içinde yazılır; kritik yönetim Audit kaydı da aynı transaction'a eklenir. `OrganizationCreated` domain olayı işlem içinde oluşur; başka context'lere açılacak Integration Event yalnızca commit sonrası Outbox üzerinden yayımlanır. İlk Owner'ı sonradan asenkron consumer ile eklemek uygun değildir; arada sahipsiz organizasyon görünür hale getirir.

### Owner transferi ve tam bir Owner invariant'ı

Transfer yalnızca mevcut Owner'ın başlatabildiği zorunlu bir use case'tir. Organization satırı transaction başında kilitlenerek aynı organizasyondaki transfer ve üyelik rol/durum değişiklikleri için serialization noktası olur. Sonra kaynak ve hedef Membership satırları sabit Membership ID sırasıyla kilitlenip doğrulanır; hedef aktif üyedir; eski Owner `Admin`, hedef `Owner` yapılır ve Audit kaydı aynı transaction'da yazılır. İki Membership değişikliği ve Organization version/ownership değişikliği tek transaction'da commit edilir.

Transaction içindeki sıralama geçici olarak sıfır Owner gösterebilir (önce eski Owner'ı Admin'e indirip sonra hedefi Owner yapmak); bu durum commit edilmez ve başka transaction tarafından görünür olmamalıdır. İşlem dışındaki her commit tam bir aktif Owner bırakır. DB'deki partial unique kısıt “en fazla bir aktif Owner”ı savunur; “en az bir” kuralını tek başına sağlamaz. Uygulama protokolü her rol değişimi/çıkarma/ayrılma akışında Organization satırını kilitler ve commit öncesi tam bir Owner doğrular. İstenirse deferred DB constraint trigger ikinci savunma olarak değerlendirilebilir; bu ek bir teknoloji kararı değildir.

Owner ayrılması/kaldırılması, yalnızca transfer işleminin başarılı sonucuyla mümkün olmalıdır. Mevcut akışta hedefin aktif Membership'i önkoşuldur; bu nedenle önce normal davet/kabul veya revoked Membership reactivation tamamlanır, sonra transfer yapılır. Davet kabulüyle hedef üyeliği oluşturup aynı transaction içinde Owner devri yapmak MVP'de kararlaştırılmamıştır. Invitation kabulünün varsayılan rolü daima Member'dır.

### Invitation kabulü ve duplicate/concurrency riski

Kabul use case'i Invitation, User ve Membership'i birlikte ele alır. Hesabı olan davetli giriş yapar; hesabı olmayan kişi davet akışında hesabını oluşturup e-posta sahipliğini doğrular. Her iki durumda da kabul eden global User davet e-postasıyla eşleşmelidir.

1. Davet bekleyen ve geçerli olmalı; davet e-postası, kabul eden hesabın e-postasıyla eşleşmelidir.
2. Aynı Organization/User Membership'i bulunur. Kayıt yoksa Member rolüyle oluşturulur; Active ise ikinci kayıt yaratmadan davet kabul edilir; Revoked ise aynı kayıt Member rolüyle yeniden Active yapılır.
3. Invitation kabul durumu ile Membership create/reactivation aynı transaction'da yazılır.
4. Kabul, Membership ve kritik Audit kaydı birlikte commit edilir; herhangi biri başarısızsa hiçbir değişiklik kalıcı olmaz.

İki paralel kabul isteği, Invitation'ı iki kez tüketmeye veya aynı üyeliği eşzamanlı oluşturup yeniden etkinleştirmeye çalışabilir. Kabul akışı önce Organization satırını, sonra Invitation ve varsa Membership satırını kilitlemelidir; tüm yollar aynı lock sırasını izlemelidir. DB'de `(organization_id,user_id)` üzerinde unique kısıt tek Membership satırını garanti eder; transaction kilitleri ve Invitation state/version kontrolü aynı davetin tek kez tüketilmesini sağlar. Yarış kaybeden istek, davet zaten kabul edilmişse Membership'e dokunmadan idempotent kabul sonucu alır. Aktif Membership için yeni bir davetin kabulü mevcut rolü/status'u değiştirmez; Revoked Membership yalnızca yeni bir Invitation kabulüyle Member rolünde yeniden etkinleştirilir. Davet iptali de Invitation satırındaki aynı durum geçişi kontrolüyle yarışa katılır. Bu kısa Membership/Invitation işlemleri Organization kilidini kullanır; görev yazımları bu kilidi almaz, böylece bütün organizasyonun task trafiği tek satır üzerinde seri hale gelmez.

Invitation kabulü Organization + Membership context'inin use case'idir; Identity & Access yeni User hesabını sağlar ve doğrulanmış kimliği/e-postayı sunar. User yaratımı ile davet/üyelik aynı DB transaction'ına dahil edilmek zorunda değildir; kullanıcı hesabı davet kabulünü tamamlayamadan yaratılmış kalabilir, ancak kabul ve Membership birlikte atomiktir.

### Membership kaldırma, görev devri ve eşzamanlı atama

Membership fiziksel olarak silinmez; `Revoked` olur. Self-leave de aynı use case ve invariant'lara tabidir. Owner önce sahipliği devretmelidir. Açık (Todo/InProgress) görevlerdeki assignee Membership referansları revocation'dan önce kaldırılır; Done görevlerdeki assignee referansı tarihsel bilgi olarak korunur. Comment ve Activity kayıtları korunur ve actor/author Membership referansı revoked olsa da geçerli kalır.

Kaldırma akışı:

1. Actor'ın yetkisi doğrulanır: Admin yalnızca Member'ı çıkarabilir; Owner Member/Admin çıkarabilir; Owner'ın kendisi transfer olmadan çıkarılamaz. Self-leave de bu akıştan geçer. Admin Owner/Admin rolünü değiştiremez ve Member'ı Admin'e yükseltemez; Admin rolü yalnızca Owner tarafından verilir/kaldırılır.
2. Organization satırı transaction başında kilitlenir. Aynı organizasyondaki Owner transfer/rol/üyelik durum değişiklikleri bu sırayı kullanır.
3. Hedef Membership satırı kilitlenir ve Active olduğu doğrulanır. Membership-removal ile Task assignment aynı satırı kilitler.
4. Work Management contract'i üzerinden bu Membership'e atanmış açık Task'ler bulunur ve assignee kaldırılır. Done Task assignee bağlantılarına dokunulmaz. Bu, Archived Project'te de çalışabilen tek sistem kaynaklı write exception'ıdır; kullanıcı Task/Comment komutları arşivde yine salt okunur kalır.
5. Membership `Revoked` yapılır; kritik Audit kaydı aynı transaction'da yazılır.
6. Task değişiklikleri, Membership durumu ve Audit kaydı tek transaction'da commit edilir. Herhangi bir hata tümünü geri alır.

Atama use case'i Organization satırını kilitlemez; her Task yazımında organizasyon düzeyinde kilit çekişmesi yaratılmamalıdır. Komut aktör ve hedef assignee Membership satırlarını sabit ID sırasıyla transaction boyunca kilitler, Membership durumlarını doğrular ve Task assignee'sini kaydeder. Membership removal ise önce Organization, sonra hedef Membership'i kilitler. Bu sıra çakışmaz: assignment önce Membership kilidini alıp commit ederse removal bekler ve ardından yeni atamayı temizler; removal önce alırsa assignment bekler, sonra Revoked durumunu görüp reddedilir. Bu, “revocation sonrasında açık görevde atama kalmaz” ve “revoked üyeye yeni atama yapılamaz” kurallarını birlikte korur.

Done görev, revoke edilmiş Membership'i tarihsel assignee olarak tutabilir. Böyle bir görev sonradan Todo/InProgress'e geçirilirse bu Membership artık aktif assignee olamayacağından aynı Task transaction'ında assignee kaldırılır. `TaskStatusChanged` ile `TaskUnassigned` ayrı domain facts olarak üretilir; eski assignee bilgisi önceki Activity kaydında korunur.

Modüller tabloya doğrudan erişmez. Organization & Membership use case'i Organization/Membership satır kilidini ve transaction koordinasyonunu sahiplenir; Work Management, açık atamaları kaldıran bir modül sözleşmesi sağlar. Bu ortak transaction sınırı iki context'in aynı PostgreSQL transaction'ında çalışmasını gerektirir; görev sayısı çok büyükse toplu işin boyutu/limitleri ürün ve operasyon kararıdır. Membership ve Project/Task kilitleri bu sırayla alınır; assignment/revoke yollarında birden fazla Membership gerekiyorsa ID sırası deterministiktir. Membership row lock'u assignment ile revoke yarışını çözer; Organization row lock'u owner ve membership yaşam döngüsü değişikliklerini serialize eder.

### Task ataması ve arşivli Project koruması

Task aggregate'i assignee User kimliği yerine aynı organizasyondaki Membership referansını tutar. Task/Comment yazma use case'i komut aktörünün Membership satırını transaction boyunca kilitler ve Active doğrular; atama varsa hedef Membership satırını da kilitler. Project ve Organization bağlamı çözülür, Project'in Archived olmadığı doğrulanır. Membership kilidi, aktörün revoke edildikten sonra yazma yapamamasını ve assignee-revoke yarışının tutarlı sıralanmasını sağlar. Done görev reopen edilirken tarihsel assignee Membership'i Revoked ise atama aynı transaction'da temizlenir.

Arşivleme ve yeniden aktifleştirme yalnızca Owner/Admin yapabilir. Project yönetim komutu actor Membership satırını kilitleyip rolü aynı transaction'da doğrular. Arşivlenmiş Project kullanıcı komutları için salt okunur olduğundan Task oluşturma, düzenleme, atama, durum değiştirme ve Comment ekleme reddedilir. Membership revoke sırasında açık atamayı kaldıran zorunlu sistem temizliği arşivde de çalışır; bu istisna kullanıcıya Task yazma yetkisi vermez. Her kullanıcı mutasyonu Project satırını kontrol transaction'ı boyunca kilitler; arşivleme/yeniden aktifleştirme de aynı Project satırını kilitler. Böylece yarışta önce tamamlanan işlem sıralanır; arşiv commit edildikten sonra hiçbir kullanıcı mutasyonu kabul edilmez. Okuma tüm aktif organizasyon üyelerine açık kalır.

## Domain Event ve Integration Event

**Domain Event**, kendi bounded context'inde başarıyla gerçekleşen iş gerçeğidir (`TaskAssigned`, `OrganizationOwnershipTransferred`). Aggregate/use case tarafından transaction kapsamında üretilir; aynı context'teki invariant gerektiren handler'lar senkron çalışabilir.

**Integration Event**, başka bounded context'in kullanması için tasarlanmış kararlı, asgari sözleşmedir. Domain Event ile aynı isim/payload olmak zorunda değildir; domain entity'sini veya hassas veriyi dışarı açmaz. Modüler monolitte context sınırını koruyan modül mesajıdır; mikroservis anlamına gelmez.

Integration Event yalnızca kaynak transaction commit edildikten sonra yayınlanır. Güvenilir yayın için Outbox kullanılır: aggregate değişikliği, zorunlu Audit kaydı ve yayımlanacak Outbox mesajı aynı PostgreSQL transaction'ında kaydedilir. Commit öncesi yayın yoktur. Commit'ten sonra Outbox publisher mesajı consumer'lara iletir; geçici hata tekrar denenir ve tüketiciler event kimliğiyle idempotent olmalıdır. Böylece DB commit olup mesaj kaybolması veya rollback olacak işlem için mesaj yayınlanması önlenir.

### Senkron ve asenkron işleme

| Akış | İşleme | Gerekçe |
|---|---|---|
| Organization + ilk Owner Membership | Senkron, tek transaction use case | Organizasyonun Owner olmadan görünür olması yasak. |
| Invitation kabulü + Membership | Senkron, tek transaction use case | Tek kabul ve tek üyelik invariant'ı. |
| Owner transferi | Senkron, tek transaction use case | Tam bir Owner kuralı korunmalı. |
| Task ataması ve aktif üyelik doğrulaması | Senkron komut doğrulaması | Geçersiz assignee ile görev commit edilmemeli. |
| Project create/archive rol kontrolü | Senkron komut doğrulaması | Yetkisiz proje yönetim komutu reddedilmeli. |
| TaskAssigned → uygulama içi Notification | Kaynak iş commit'inden sonra asenkron/yeniden denenebilir | Bildirim arızası atamayı geri almamalı. |
| Task/Comment/Membership olayı → Activity read model | Commit sonrası asenkron/yeniden kurulabilir | Activity türetilmiş kullanıcı görünümüdür. |
| Kritik yönetim/güvenlik eylemi → Audit kaydı | Aynı transaction içinde senkron | Eylem commit olduysa zorunlu Audit kaydı da commit olmalı; Audit yazılamazsa eylem rollback edilir. |
| Kaynak transaction → Outbox Integration Event | Outbox kaydı kaynak işlemle aynı transaction; yayın yalnız commit sonrası asenkron | Güvenilir, yeniden denenebilir teslimat. |

Cross-context handler, başka modülün aggregate'ini veya tablosunu doğrudan değiştirmemelidir. Gerekli atomik invariant varsa olayı geciktirmek yerine açık use case ve transaction koordinasyonu tercih edilir. Notification/Activity gibi türetilmiş işler Outbox üzerinden commit sonrası işlenir; yeniden denenebilir ve duplicate event'e dayanıklı olmalıdır.

### Domain Event kataloğu

| Domain Event | Üreten context | Anlam / işlem noktası | İşleme kararı ve olası consumer |
|---|---|---|---|
| `OrganizationCreated` | Organization & Membership | Organization ve ilk Owner Membership birlikte commit edilmiştir. | Synchronous use case; Audit aynı transaction, Integration Event Outbox'tan commit sonrası. |
| `InvitationIssued` | Organization & Membership | Davet oluşturulmuştur. | Davet ve kritik yönetim Audit kaydı senkron aynı transaction; varsa uygulama içi bildirim/Activity Outbox sonrası. |
| `InvitationAccepted` | Organization & Membership | Invitation kabul edildi ve Membership oluşturuldu/yeniden etkinleştirildi. | Tek transaction; Audit aynı transaction, Integration Event commit sonrası. |
| `MembershipRoleChanged` | Organization & Membership | Üyenin yetkili rolü değişmiştir. | Organization ve Membership kilitleriyle senkron; Audit aynı transaction, Activity Outbox sonrası. |
| `MembershipRevoked` | Organization & Membership | Açık task atamaları temizlendikten sonra Membership Revoked olmuştur. | Membership + Task cleanup + Audit tek transaction; Activity/Integration Event commit sonrası. |
| `OrganizationOwnershipTransferred` | Organization & Membership | Hedef Owner olur, eski Owner Admin olur. | Atomik, org kilitli transaction; Audit aynı transaction; Integration Event commit sonrası. |
| `ProjectCreated` | Project & Work Management | Aktif organizasyonda proje yaratılmıştır. | Actor Owner/Admin rolü senkron doğrulanır; Audit aynı transaction; Activity Integration Event'i commit sonrası. |
| `ProjectArchived` | Project & Work Management | Proje salt okunur Archived duruma geçmiştir. | Actor Owner/Admin rolü senkron doğrulanır; Audit aynı transaction; Activity commit sonrası. |
| `ProjectReactivated` | Project & Work Management | Archived proje aktif duruma dönmüştür. | Actor Owner/Admin rolü senkron doğrulanır; Audit aynı transaction; Activity commit sonrası. |
| `TaskCreated` | Project & Work Management | Aktif projede görev oluşturulmuştur. | Üyelik ve proje durumu senkron doğrulanır; Activity commit sonrası. |
| `TaskDetailsChanged` | Project & Work Management | Başlık/açıklama gibi görev ayrıntıları değişmiştir. | `TaskAssigned` ve `TaskStatusChanged` yerine kullanılmaz; bu alanları kapsamaz. Activity commit sonrası. |
| `TaskPriorityChanged` | Project & Work Management | Görev önceliği değişmiştir. | Ayrı spesifik olay; Activity gerekirse commit sonrası. |
| `TaskDueDateChanged` | Project & Work Management | Görev bitiş tarihi değişmiştir. | Ayrı spesifik olay; Activity gerekirse commit sonrası. |
| `TaskAssigned` | Project & Work Management | Aktif assignee Membership atanmış veya başka aktif Membership'e değiştirilmiştir. | Aktif Membership/project doğrulaması senkron; Notification ve Activity Outbox sonrası. |
| `TaskUnassigned` | Project & Work Management | Assignee bağlantısı kaldırılmıştır (membership revoke veya Done→open dönüşünde revoked historical assignee temizliği). | Membership revoke akışında kaynak transaction ile birlikte; Activity/Integration Event yalnız commit sonrası Outbox'tan. |
| `TaskStatusChanged` | Project & Work Management | Görev durumu Todo/InProgress/Done arasında değişmiştir. | Serbest geçiş; Activity commit sonrası. |
| `CommentAdded` | Collaboration | Aktif Project'e aktif üye tarafından yorum eklenmiştir. | Senkron doğrulama; Activity Integration Event'i commit sonrası. |
| `NotificationCreated` | Collaboration | Alıcı için uygulama içi bildirim kaydedilmiştir. | Kaynak event sonrası Collaboration işlemi; kaynak görev işleminin başarısını değiştirmez. |

Genel `TaskUpdated` olayı kullanılmaz. Task alanlarına özgü olaylar (`TaskAssigned`, `TaskUnassigned`, `TaskStatusChanged`, `TaskDetailsChanged`, `TaskPriorityChanged`, `TaskDueDateChanged`) tek değişiklik için birbiriyle çakışan Activity veya bildirim üretimini önler. Domain Event katalogdaki iş gerçeğidir; Integration Event, gereken consumer'lar için ayrı ve asgari sözleşme olarak Outbox'tan yayınlanır.

## Modül bağımlılık ve veri sahipliği kuralları

1. Her bounded context kendi aggregate'lerinin ve tablolarının tek sahibidir. Kritik komut Audit kaydını Audit public write contract'iyle aynı transaction'a ekler; başka modül Audit tablosuna doğrudan yazmaz.
2. Bir modül başka modülün tablolarını doğrudan sorgulamaz, güncellemez veya foreign table gibi kullanmaz. İhtiyaç, modülün public query/command sözleşmesiyle karşılanır.
3. Context'ler arası referanslar domain kimliği ve sözleşme üzerinden taşınır; diğer modülün ORM/model sınıfı paylaşılmaz.
4. Domain modülleri UI/transport, veritabanı şema modeli veya bildirim sağlayıcısı detaylarına bağımlı olmaz.
5. Bağımlılık yönü use case'lerden domain'e; modüller arası port/contract'e doğru olmalıdır. Döngüsel modül bağımlılığı yasaktır.
6. Aynı PostgreSQL veritabanı ve ortak şema operasyonel tercihtir; ortak tablo sahipliği anlamına gelmez. Cross-module transaction yalnızca belirtilen tutarlılık akışlarında application service tarafından koordine edilir.
7. Activity, Notification ve Audit tüketicileri kaynak modülün domain tablolarını tarayarak olay keşfetmez; açık event/read/write contract kullanır. Integration Event Outbox kaydı kaynak transaction'a dahildir ve yalnızca commit sonrası yayınlanır.

## Multi-tenant uygulama ve veritabanı korumaları

### Uygulama/domain seviyesi

- Kimlik doğrulama kullanıcıyı tanımlar; her use case ayrıca aktif organizasyon üyeliğini ve eylem rolünü yetkilendirir.
- Tenant bağlamı kullanıcı girdisinden tek başına kabul edilmez. Organizasyon, kaynak nesnenin gerçek sahipliği ve kullanıcının Membership'iyle doğrulanır.
- Project erişimi aktif Organization Membership'inden türetilir; Project Membership kontrolü yapılmaz çünkü MVP'de model yoktur.
- Task, Comment, Notification, Activity ve Audit okumaları organizasyon/alıcı yetkisiyle sınırlandırılır.
- Task assignee ve Comment author aynı organization_id ile eşleşen Membership'e bağlanır; yazma anında Membership Active olmalıdır. Revoked Membership geçmiş Done assignee/Comment/Activity referansı için korunur.
- Negatif test senaryoları başka tenant ID veya kaynak ID kullanarak erişim girişimlerini kapsamalıdır.

### PostgreSQL seviyesi

- Membership'te `(organization_id,user_id)` unique olmalıdır; revoked satır fiziksel silinmediği için yeniden davet aynı satırı etkinleştirir. Organization başına en fazla bir aktif Owner DB kısıtıyla desteklenir.
- Project `(organization_id,id)` anahtarını sunar; Task `(organization_id,project_id)` bileşik FK ile aynı tenant Project'e bağlanır. Task assignee ve Comment author `(organization_id,membership_id)` üzerinden aynı tenant Membership'e bileşik FK ile bağlanır. Membership satırı korunur; aktiflik yazma use case'i ve revoke/assignment kilit protokolüyle doğrulanır.
- Task→Comment ilişkisi de `(organization_id,task_id)` üzerinden tenant eşleşmesini korur. MVP Notification organizasyon kapsamındadır; organization_id ile alıcı Membership aynı tenant'a ait olmalıdır.
- Tenant'a ait her sorgu organization scope taşır ve kaynak satırın organization'ı ayrıca doğrulanır. Bileşik FK yanlış tenant bağlantılarını engeller; uygulama authorization'ının yerini almaz.
- Activity `organization_id` taşır. AuditRecord `organization_id` nullable olabilir: doluysa tenant yönetim/audit kaydıdır; null ise yalnızca global güvenlik kaydıdır. Bu iki tür farklı erişim ve tenant filtreleme kurallarına sahiptir.
- RLS MVP için zorunlu değildir. Uygulama authorization, tenant-aware sorgular ve bileşik DB kısıtları MVP korumalarıdır; RLS sonraki aşamada değerlendirilecektir.

### DB kısıtları ve uygulama transaction protokolünün sınırı

| Koruma | DB sorumluluğu | Uygulama transaction sorumluluğu |
|---|---|---|
| Membership kimliği | `(organization_id,user_id)` tekilliği; revoked üyelik de aynı satırdır. | Davet kabulü/yeniden etkinleştirme ve revocation durum geçişini yetkiyle koordine etmek. |
| Owner sayısı | En fazla bir aktif Owner kısıtı; role/status değer kümeleri ve tenant FK'leri. Ertelenmiş doğrulama, commit anında en az bir Owner kontrolüne ek savunma olabilir. | Organization satırını kilitlemek; create, transfer, role change, revoke ve leave akışlarında commit öncesi tam bir aktif Owner olduğunu doğrulamak. |
| Tenant ilişkileri | Project→Organization, Task→Project, Task→assignee Membership, Comment→Task/author Membership için ortak organization_id'yi içeren bileşik FK. | Kullanıcının tenant erişimini ve actor/assignee Membership Active durumunu doğrulamak; tüm sorguları tenant scope ile yapmak. |
| Membership revoke ve Task assignment | Membership satırı FK hedefi olarak korunur; silinmez. | Her iki yol aynı Membership satırını transaction boyunca kilitler; removal açık Task atamalarını temizleyip sonra Revoked yapar. |
| Audit/Outbox | Audit scope tutarlılığı ve kalıcı kayıt; Outbox mesajı kaynak DB state'inden ayrı commit olmamalı. | Kritik eylem + Audit + Integration Event Outbox kaydını aynı transaction'da commit etmek; publish'i yalnızca commit sonrasında yapmak. |

Unique/FK/check kısıtları tek başına yetkiyi veya “en az bir aktif Owner” kuralını bütünüyle sağlayamaz. Transaction protokolü de doğrudan DB yazımlarına karşı tek başına koruma değildir; modül sahipliğiyle tüm yazma yolları aynı use case sınırından geçmelidir. Deferred DB doğrulaması ek savunmadır; ürünün sahiplik kuralını değiştirmez.

