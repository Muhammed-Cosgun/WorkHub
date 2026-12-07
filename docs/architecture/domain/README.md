# WorkHub Domain Model

## Amaç ve karar durumu

Bu doküman WorkHub'ın ilk sürüm domain modelini ve modüler monolit içindeki sınırlarını tanımlar. Kesin MVP kararları model ve invariant'lara işlenmiştir; doğrulanmamış ürün tercihleri yalnızca “Açık kararlar” altında tutulur.

Kesin MVP kararları: modular monolith; ortak PostgreSQL veritabanı ve şema; global User; çok organizasyonlu üyelik; bağımsız Organization, Membership, Invitation, Project ve Task aggregate root'ları; Project Membership yok; Owner/Admin/Member rolleri; organizasyon başına tam bir aktif Owner; tüm aktif üyeler bütün projeleri görür; Todo/InProgress/Done geçişleri serbest; Low/Medium/High/Urgent öncelik ve varsayılan Medium; uygulama içi bildirimler. Yetki, davet, üyelik iptali ve arşiv kuralları aşağıda kesin MVP davranışı olarak yazılmıştır.

Mikroservis, SSO, özel workflow, proje bazlı yetki ve AI MVP kapsamı dışındadır. Kimlik doğrulama ile organizasyon bazlı yetkilendirme ayrı sorumluluklardır.

## Domain sözlüğü

| Terim | Tanım |
|---|---|
| User | Organizasyonlardan bağımsız global hesap. E-posta ve parola ile kimlik doğrular; organizasyon rolü taşımaz. |
| Organization | Membership ve Project sahipliği ile tenant sınırını tanımlayan çalışma organizasyonu. |
| Membership | User-Organization ilişkisi. Active veya Revoked yaşam döngüsü ve Owner/Admin/Member rolü vardır; revoked kayıt korunur. |
| Invitation | Bir e-posta adresini belirli bir Organization'a davet eder. Hesabı olan kullanıcı giriş yaparak kabul eder; hesabı olmayan davet üzerinden kayıt olabilir. Kabul yeni/yeniden etkinleştirilen Membership'e Member rolü verir. |
| Project | Tek bir Organization'a ait çalışma alanı. Tüm aktif üyeler görebilir. Archived proje kullanıcı komutlarına salt okunurdur; Owner/Admin yeniden aktifleştirebilir. Membership revoke için açık atama temizliği sistem invariant'ı olarak yapılabilir. |
| Task | Bir Project'e bağlı görev; başlık, açıklama, durum, öncelik, isteğe bağlı assignee Membership ve isteğe bağlı bitiş tarihi taşır. |
| TaskStatus | Todo, InProgress veya Done. Her durumdan diğerine geçiş serbesttir; Done görev yeniden açılabilir. |
| Priority | Low, Medium, High veya Urgent. Yeni Task için varsayılan Medium. |
| Comment | Bir Task hakkındaki kullanıcı katkısı; yazar organizasyon Membership'i üzerinden kaydedilir. Membership revoked olsa da yorum geçmişi korunur. |
| Notification | Organizasyon üyeliğine gönderilen uygulama içi bildirim; bağımsız okunma durumu vardır. |
| Activity | Ekip çalışmasını görünür kılan kullanıcı odaklı, append-only olay kaydı/read model. |
| Audit | Güvenlik ve hesap verebilirlik için kısıtlı erişimli, append-only eylem kaydı. Activity ile aynı kavram değildir. |

## Entity, Value Object ve aggregate tasarımı

### Entity ve Value Object listesi

| Model | Tür | Aggregate / sahiplik | Gerekçe |
|---|---|---|---|
| User | Entity ve Aggregate Root | Identity & Access / User aggregate | Global kimliği ve hesap yaşam döngüsü organizasyonlardan bağımsızdır. Membership'leri User içine alınmaz; sayıları ve organizasyon yaşam döngüleri bağımsızdır. |
| Organization | Entity ve Aggregate Root | Organization aggregate | Organizasyon kimliği, adı ve sahiplik sürecinin köküdür. Membership/Project koleksiyonları içine gömülmez; büyüyebilir ve ayrı işlemlere sahiptir. |
| Membership | Entity ve Aggregate Root | Membership aggregate | Her kullanıcı-organizasyon üyeliği ayrı değişir. Aynı (Organization, User) çifti için tek kayıt vardır; Revoked durumdan yeniden etkinleştirilir. |
| Invitation | Entity ve Aggregate Root | Invitation aggregate | Bir davetin kabul/iptal yaşam döngüsü bağımsızdır; kabul use case'i Membership ile atomik olarak koordine eder. |
| Project | Entity ve Aggregate Root | Project aggregate | Proje oluşturma/arşivleme kendi tutarlılık sınırıdır. Task'ler proje içine gömülmez. |
| Task | Entity ve Aggregate Root | Task aggregate | Görev durumu, önceliği, ataması ve proje ilişkisi birlikte değişen görev tutarlılığıdır. |
| Comment | Entity ve Aggregate Root | Collaboration / Comment aggregate | Yorumlar bağımsız eklenir ve potansiyel olarak sınırsız büyür; Task içine liste olarak eklemek Task aggregate'ini şişirip eşzamanlı yazımları bağlar. Ayrı root, yorum yaşam döngüsünü yönetir; Task ve yazar Membership ilişkileri aynı tenant'ta doğrulanır. |
| Notification | Entity ve Aggregate Root | Collaboration / Notification aggregate | Okunma durumu alıcı Membership başına bağımsız değişir; User aggregate'ine sınırsız bildirim koleksiyonu eklenmez. |
| EmailAddress | Value Object | User veya Invitation değeri | E-posta kimlik değeri, normalleştirme/eşitlik anlamını tek yerde taşır; kendine ait yaşam döngüsü yoktur. |
| OrganizationRole | Value Object / kapalı değer kümesi | Membership değeri | Yalnızca Owner, Admin, Member değerlerini alır; ayrı entity değildir. |
| TaskStatus | Value Object / kapalı değer kümesi | Task değeri | Yalnızca Todo, InProgress, Done değerlerini alır. Geçiş kısıtı yoktur. |
| Priority | Value Object / kapalı değer kümesi | Task değeri | Low, Medium, High, Urgent; Task oluşturulurken varsayılan Medium. |
| DueDate | Value Object (isteğe bağlı) | Task değeri | Tarih değeri görevden bağımsız kimlik/yaşam döngüsü taşımaz. Saat dilimi veya saat bilgisi gerekip gerekmediği açık karardır. |

Entity ile Aggregate Root aynı şey değildir: Aggregate Root bir entity'dir ve aggregate'in dışarıya açık tutarlılık sınırını korur; her entity root değildir. Comment bu modelde hem entity hem kendi root'udur. Activity/Audit kullanıcı tarafından yaşam döngüsü yönetilen aggregate'ler değil, append-only kayıt/read model yaklaşımıdır.

### Aggregate tutarlılık sınırları

| Aggregate Root | Kendi sınırında koruduğu tutarlılık | Diğer aggregate'lere ilişkin doğrulama |
|---|---|---|
| User | Global e-posta benzersizliği; hesap durumu ve kimlik doğrulama hesabının tutarlılığı. | Üyelik ve rol kontrolü Organization & Membership tarafından yapılır. |
| Organization | Organizasyon kimliği, adı, arşiv/aktif yaşam döngüsü. | Owner Membership ile aynı anda yaratılır; Owner sayısı Membership'lerle çapraz işlem kuralıdır. |
| Membership | Bir Organization+User ilişkisi ve rolü; Active/Revoked yaşam döngüsü. Fiziksel silinmez. | Owner sayısı organizasyon düzeyinde çapraz aggregate invariant'tır. Revocation, açık görev atamalarını temizleyen işlemle koordine edilir. |
| Invitation | Davet durumu; bekleyen davetin bir defa kabul/iptal edilmesi. | Kabul sırasında User bulunması ve Membership'in oluşturulması aynı tutarlı use case içinde koordine edilir. |
| Project | Organizasyon bağı, proje alanları, Active/Archived durumu. Archived salt okunurdur. | Oluşturma/arşivleme/yeniden aktifleştirme için Owner/Admin doğrulanır; arşiv kontrolü Task/Comment komutlarında da uygulanır. |
| Task | TaskStatus, Priority, görev alanları ve assignee Membership referansı. | Project ile aynı organization_id; assignee aynı organizasyonun Membership'i olmalı. Atama için aktif üyelik gerekir. Archived Project'te tüm kullanıcı mutasyonları reddedilir; açık atamayı revocation için temizleyen sistem use case'i istisnadır. |
| Comment | Yorum metni, yazar Membership'i ve hedef Task referansı. | Task ile aynı tenant ve Project aktif olmalı; yazar Membership'i aktif olmalı. Sonradan revoked üyeliğin yazdığı yorum korunur. |
| Notification | Tek alıcı bildirimin içeriği ve okunma durumu. | Alıcı/organizasyon bağlamı olay tüketilirken doğrulanır; bildirim başarısızlığı kaynak iş işlemini geri almaz. |

Cross-aggregate kuralların uygulama katmanında koordine edilmesi, aggregate'leri tek büyük Organization veya Task içine toplamaktan daha dar tutarlılık sınırları sağlar. Tek işlem gerektiren akışlar aşağıda belirtilmiştir.

## Business Invariant kataloğu

| ID | Invariant | Koruma sahibi / sınırı |
|---|---|---|
| INV-01 | User e-posta adresi global olarak benzersiz ve kimlik eşitliği için normalleştirilmiştir. | Identity & Access / User; kalıcı benzersizlik koruması da gerekir. |
| INV-02 | Aynı Organization+User çifti için tek Membership kaydı bulunur; yeniden davet revoked kaydı re-activate eder, ikinci satır yaratmaz. | Organization & Membership / Membership; unique (organization_id,user_id). |
| INV-03 | Membership rolü Owner, Admin, Member değerlerinden biridir. | Membership aggregate. |
| INV-04 | Her organizasyonda tam olarak bir aktif Owner bulunur. Organization ve ilk Owner Membership aynı transaction'da yaratılır; transfer atomiktir. | Organization satırını kilitleyen uygulama transaction protokolü; DB kısıtları ek savunmadır. |
| INV-05 | Owner, transfer tamamlanmadan ayrılamaz veya çıkarılamaz. Transferde eski Owner Admin olur. | Yalnızca mevcut Owner'ın başlattığı transfer use case'i. |
| INV-06 | Owner/Admin davet edebilir; Member edemez. Kabul edilen davet yeni/yeniden etkinleşen üyeliğe Member rolü verir. | Organization & Membership authorization policy. |
| INV-07 | Admin yalnızca Member çıkarabilir; Owner/Admin rolünü değiştiremez ve Member'ı Admin'e yükseltemez. Yalnızca Owner Admin rolü verir veya kaldırır. | Ayrı eylem ve hedef rol bazlı authorization policy. |
| INV-08 | Yalnızca aktif organizasyon üyeleri projeleri görüntüler; hepsi tüm projeleri görebilir. Archived proje kullanıcı komutlarına salt okunurdur; Owner/Admin yeniden aktifleştirebilir. Revocation için sistemin açık assignee temizliği istisnadır. | Organization access policy; archived durum tüm kullanıcı mutasyonlarında denetlenir. |
| INV-09 | Aktif üyeler aktif projelerde görev oluşturup düzenleyebilir, atayabilir, durum değiştirebilir ve yorum yazabilir. | Her use case üyeliği doğrular; archived project mutasyonları reddedilir. |
| INV-10 | Task assignee, aynı organization'a ait Membership olmalıdır. Atama için Membership Active olmalı. Revocation'dan önce açık Task assignee bağlantısı kaldırılır; Done Task tarihsel assignee'yi korur. Revoked assignee'li Done Task yeniden açılırsa assignee temizlenir, Activity geçmişi kalır. Archived Project'te kullanıcı mutasyonları reddedilir; revocation cleanup sistem istisnasıdır. | Task assignment/status ve Membership removal koordinasyonu; tenant-aware FK ve Membership satır kilidi. |
| INV-11 | TaskStatus yalnızca Todo, InProgress, Done; geçişler serbest ve Done'dan geri dönüş mümkündür. Reopen sırasında revoked tarihsel assignee aktif atama olarak taşınmaz. | Task aggregate. |
| INV-12 | Priority yalnızca Low, Medium, High, Urgent; yeni Task varsayılan Medium alır. | Task aggregate / Priority VO. |
| INV-13 | Invitation kabulü ile Membership oluşturma/yeniden etkinleştirme tek transaction'dır. Aktif üyelikte duplicate oluşmaz; Revoked üyelik Member rolüyle yeniden Active olur. | Invitation + Membership application transaction, unique (organization_id,user_id), concurrency control. |
| INV-14 | Notification bir organizasyon Membership'ine aittir; yalnızca alıcı üye bildirimi okunmuş olarak işaretleyebilir. | Notification aggregate ve tenant/recipient yetkilendirmesi. |
| INV-15 | Activity ve Audit geçmiş kayıtları append-only'dir; iş verisi değişikliği bunların erişim/saklama politikasını karıştırmaz. | Collaboration/Audit kayıt politikaları. |
| INV-16 | Project, Task, Comment ve Membership ilişkileri organization_id bakımından eşleşir; cross-tenant referans kurulamaz. | Bileşik foreign key'ler ve tenant-aware sorgular. |

## Yetkilendirme matrisi

Kimlik doğrulama “bu kim?” sorusunu; organizasyon yetkilendirmesi “bu kullanıcı bu organizasyonda hangi eylemi yapabilir?” sorusunu cevaplar. Başarılı giriş, herhangi bir organizasyona erişim hakkı vermez.

| Eylem | Owner | Admin | Member | Not |
|---|---:|---:|---:|---|
| Organizasyon projelerini görüntüleme | Evet | Evet | Evet | Yalnızca aktif üyelikle. |
| Proje oluşturma | Evet | Evet | Hayır | Kesin karar. |
| Proje arşivleme | Evet | Evet | Hayır | Kesin karar. |
| Projeyi yeniden aktifleştirme | Evet | Evet | Hayır | Archived projeyi salt okunur durumdan çıkarır. |
| Task oluşturma/düzenleme/atama/durum değiştirme | Evet | Evet | Evet | Yalnızca aktif projede; assignee aktif aynı-org Membership olmalı. |
| Comment ekleme | Evet | Evet | Evet | Yalnızca aktif üyelik ve aktif Project. |
| Üye davet etme | Evet | Evet | Hayır | Kabul edilen davet Member rolü verir. |
| Member çıkarma | Evet | Evet | Hayır | Açık Task atamaları önce kaldırılır. |
| Admin çıkarma / Admin rolünü değiştirme | Evet | Hayır | Hayır | Yalnızca Owner Admin rolünü verir veya kaldırır. |
| Member'ı Admin'e yükseltme | Evet | Hayır | Hayır | Yalnızca Owner. |
| Owner devretme | Evet | Hayır | Hayır | Yalnızca mevcut Owner; eski Owner Admin olur. |
| Organizasyondan ayrılma | Evet* | Evet | Evet | *Owner önce devreder; açık görev atamaları kaldırılır. |
| Kendi bildirimini okundu işaretleme | Evet | Evet | Evet | Yalnızca kendi bildirimi. |

## Açık kararlar

- **Invitation yaşam döngüsü:** Davet süresi, tekrar gönderme, iptal, zaten aktif üyenin daveti ve davet e-postası değişikliği davranışı belirlenmelidir.
- **Owner transfer hedefi:** Mevcut akış hedefin önceden aktif Membership sahibi olmasını gerektirir. Davet kabulüyle hedef üyeliği yaratıp aynı akışta Owner devri desteklenecek mi belirlenmelidir.
- **Membership removal kapasitesi:** Çok sayıda açık görev ataması için toplu devir/kaldırma deneyimi ve limitleri belirlenmelidir; iptal öncesi atama temizliği kararı kesindir.
- **DueDate anlamı:** Gün bazlı tarih mi, yoksa saat/zaman dilimi olan deadline mı gerektiği kararlaştırılmalıdır.
- **Comment yaşam döngüsü:** Düzenleme/silme ve kullanıcı hesabı silinirse yazar bilgisinin gösterimi belirlenmelidir. Membership revoked olması yorumları silmez.
- **Silme ve saklama:** User/Organization silme, audit saklama ve dışa aktarma politikası eksiktir.

## Mimari riskler

- **Owner invariant'ı:** Veritabanındaki tekil aktif Owner kısıtı “en fazla bir” garantiler; “en az bir” garantisi uygulama transaction protokolüyle sağlanır. Uygulama dışı DB yazımları veya hatalı bakım işlemleri bu invarianti ihlal edebilir.
- **Tenant izolasyonu:** MVP'de RLS yoktur. Uygulama authorization, tenant-aware sorgular ve bileşik DB kısıtları temel korumalardır; bir sorgu filtresi hatası veri sızıntısı riski oluşturur. RLS sonraki aşamada değerlendirilecektir.
- **Büyük Membership removal:** Revocation ve açık görev atamalarının temizlenmesi tek transaction'dır; çok sayıda görev halinde işlem süresi/kilit kapsamı artabilir. Ürün/operasyon ölçeğiyle sınırlar belirlenmelidir.

