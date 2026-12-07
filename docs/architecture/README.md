# WorkHub Software Architecture

## Durum ve kararların kapsamı

Bu doküman onaylanan mimari yönü ve onu uygulama kurallarını bir araya getirir. ADR-003 yalnızca testlerle doğrulanmış dar assembly/contract sınırları için **Accepted** durumundadır; ADR-001, ADR-002 ve ADR-004–008 **Proposed** kalır. Accepted kapsamı Clean/Onion'ın tüm prensiplerini veya production dependency graph'ını kapsamaz. Domain kurallarının tek doğruluk kaynağı [domain model dokümanlarıdır](domain/README.md), [tutarlılık ve olay kuralları](domain/consistency-and-events.md) ve [domain diyagramlarıdır](domain/diagrams.md); bu reconciliation sırasında domain belgeleri değiştirilmemiştir.

Architecture Validation sonuçları [Evidence Matrix](validation/evidence-matrix.md) içinde ADR'lere göre eşleştirilmiştir. Spike'ın test envanteri ve çalıştırma kaydı [architecture-validation README](../../architecture-validation/README.md) içindedir. Bu dokümanlardaki test sonuçları ilgili Phase 1–4 çalıştırmalarının kayıtlarıdır; bu reconciliation sırasında testler yeniden çalıştırılmamıştır.

Kesinleşen MVP teknik yönü: Modular Monolith; bounded context başına Domain ve Application assembly'leri; tek `WorkHub.Persistence` projesi ve tek scoped `WorkHubDbContext`; EF Core/PostgreSQL; HTTP'den bağımsız Application Orchestration; React + TypeScript; ASP.NET Core; REST/OpenAPI; transactional Outbox. Background worker ayrı bir logical project/host sorumluluğudur ve başlangıçta API ile aynı process'te çalışır. Bu teknik yön ADR'lerin Proposed statüsünü değiştirmez; spike production API/host, tam Clean/Onion kuralları veya deployment'ı uygulayıp doğrulamamıştır.

**Persistence topology:** MVP için tek scoped EF Core `WorkHubDbContext` seçilmiştir. Seçili cross-module commit/rollback davranışları spike'ta doğrulanmıştır; bu kanıt production migration'larını veya tüm yazma sahipliği kurallarını doğrulamaz. Modül başına DbContext ve ortak transaction alternatifi denenmedi; MVP yönü değildir. Modül bazlı EF eşlemeleri ve tablo yazma sahipliği tek Persistence projesi içinde korunur. Ayrıntılar [teknik foundation](technical-foundation/solution-structure.md) ve [ADR-004](adr/ADR-004-data-ownership-and-tenancy.md)'tedir. Browser SPA için HttpOnly cookie + ASP.NET Core Identity önerisi [ADR-008](adr/ADR-008-authentication-and-session.md)'de Proposed durumundadır.

## Mimari stillerin ilişkisi

- **Modular Monolith** deployment, modül sınırları ve tek backend release yaklaşımıdır.
- **DDD** domain kavramlarını, aggregate tutarlılık sınırlarını ve bounded context'leri tanımlar.
- **Clean/Onion** modül içi bağımlılık yönünü düzenler: dış katmanlar içe bağımlıdır.
- **Ports & Adapters** değişebilir dış sistem ve modül sınırlarını interface/adapter ile yalıtır.
- **Vertical Slice** Application use case'lerini feature/akış odaklı düzenleme seçeneğidir; diğer stillerin alternatifi değildir.

Bu bileşim gereksiz katman üretmemelidir: port yalnızca gerçek bir değişim sınırı, test izolasyonu veya modül sözleşmesi gerekiyorsa tanımlanır.

## Architecture Validation kaydı

Spike README'sinde kayıtlı son sonuç: build **0 warning / 0 error**; test **36 passed / 0 failed / 0 skipped**, bunun **32'si PostgreSQL integration**, **4'ü architecture testidir**. Kapsanan fazlar: Phase 1 transaction/rollback; Phase 2A Assignment/Revoke concurrency; Phase 2B Owner/Invitation concurrency; Phase 2C authorization concurrency; Phase 3 tenant isolation; Phase 4 Outbox reliability. Bu sonuç [architecture-validation README](../../architecture-validation/README.md)'de kayıtlıdır; bu dokümantasyon reconciliation çalışmasında komutlar yeniden çalıştırılmadı. Test bazında kanıt ve kapsam sınırları [Evidence Matrix](validation/evidence-matrix.md) içindedir. Bunlar spike testleridir; production davranışının tamamına dair garanti değildir.

## Final Architecture Overview

```mermaid
flowchart TB
    WEB["React + TypeScript Web Client"] -->|"REST / OpenAPI"| API["ASP.NET Core API Host"]
    API --> ORCH["Application Orchestration<br/>HTTP'den bağımsız cross-module workflows"]
    API --> MODS["Modular Monolith modules<br/>Identity · Organization · Work · Collaboration · Audit"]
    ORCH --> MODS
    API -. "same process; separate logical worker project" .-> BG["BackgroundService / Outbox worker"]
    BG --> OUTBOX["Transactional Outbox"]
    MODS --> PG[("PostgreSQL<br/>shared DB and schema")]
    OUTBOX --> PG
    BG --> EMAIL["External Email Provider<br/>provider TBD"]
```

Worker ayrı logical project/sorumluluk olarak API ile aynı process'te başlar; ayrı OS process veya bağımsız `IHost` olarak çalışması MVP kararı değildir. Hosted runtime spike'ta çalıştırılmadı. Outbox publisher HTTP handler içinde çalışmamalıdır. E-posta sağlayıcısı davet/hesap e-postaları için planlanan dış entegrasyondur; sağlayıcı seçimi ve gönderim kapsamı kesin değildir. Harici Identity Provider MVP tasarımına dahil değildir.

## Sistem bileşenleri ve bounded context eşlemesi

| Bounded Context / bileşen | Uygulama modülü ve sahip olduğu sorumluluk |
|---|---|
| Identity & Access | Global User, e-posta/parola authentication. Organizasyon rolünü yönetmez. |
| Organization & Membership | Organization, tekil User-Organization Membership, Invitation, Owner/Admin/Member rolleri ve sahiplik yaşam döngüsü. |
| Project & Work Management | Project ve Task aggregate'leri; archived read-only, task status/priority ve atama kuralları. |
| Collaboration | Comment, Membership'e bağlı uygulama içi Notification ve Activity read model/append-only kayıtları. |
| Audit | Tenant yönetim denetimi ve organization_id içermeyen GlobalSecurity kayıtları. |
| API Host | HTTP, authentication middleware, endpoint/contract adaptasyonu. Domain orkestrasyonu yapmaz. |
| Application Orchestration | RevokeMembership, cross-module Task assignment gibi birden fazla modül ve aynı transaction gerektiren use case'ler. HTTP'den bağımsızdır. |
| BackgroundService / Outbox | Commit edilmiş Outbox kayıtlarını teslim eder; aynı process içindeki ayrı host rolüdür, domain modülü değildir. |
| PostgreSQL | Ortak database/schema ve tenant-aware ilişkisel bütünlük. Her modül kendi tablolarının yazma sahibidir. |

## Application Orchestration

Cross-module workflows HTTP katmanından bağımsız bir Application Orchestration bileşeninde yaşar. API Host yalnızca uygun workflow handler'ına çağrı yapar. Workflow modüllerin public Application contract'lerini ve bir transaction boundary'yi kullanır; hiçbir modülün Infrastructure veya EF Core modelini dışarı açmaz. Tek modüllü use case'ler kendi modülünün Application katmanında kalır.

**RevokeMembership** tek transaction'da Organization ve hedef Membership kilidini alır, Membership aktifliğini kilit sonrasında doğrular, Work Management contract'iyle açık Task assignee bağlantılarını temizler, Organization contract'iyle Membership'i Revoked yapar, kritik Audit ve Outbox kayıtlarını yazar ve commit eder. Owner sahipliği devredilmeden Owner revoke edilemez. Done Task assignee geçmişi korunur; açık görevlerde atama kaldırılır. Phase 1 PostgreSQL entegrasyon testleri, başarılı commit ve üç hata enjeksiyon noktasında bağımsız context'ten rollback'i doğrulamıştır. Phase 2A iki Assignment/Revoke sıralamasını gerçek PostgreSQL session'larında doğrulamıştır. Bu kanıt seçili spike akışlarıyla sınırlıdır; tüm revoke varyantlarını veya production API akışını doğrulamaz. Ayrıntı: [Evidence Matrix](validation/evidence-matrix.md).

**Task assignment ve revoke lock protokolü:** Assignment ve revoke aynı Membership satırını transaction boyunca kilitler; Membership `Active` durumu kilit alındıktan sonra okunur. Assignment bu kilidi önce alıp commit ederse revoke sonrasında atamayı bulup temizler. Revoke önce kilidi alıp Membership'i Revoked yaparsa bekleyen assignment kilidi aldıktan sonra aktiflik kontrolünde reddedilir. Phase 2A bu iki sıralamayı farklı PostgreSQL backend PID'leri ve `pg_blocking_pids()` ile doğrulamıştır.

Lock sırası: membership yaşam döngüsü değişikliğinde `Organization → Membership satırları (ID sıralı) → ilgili Project/Task satırları (ID sıralı)`; assignment'ta `actor/assignee Membership satırları (ID sıralı) → Project → Task` (Organization satırı alınmaz). Invitation kabulü Organization kilidini alır, ardından Invitation ve Membership kilitlerini alır. Phase 2A–2C, assignment/revoke, owner transferi, invitation kabulü ve invitation/role-change akışlarındaki seçili kilit ve eşzamanlılık davranışlarını test etmiştir. Bu testler genel lock-order ispatı değildir. Deadlock üretimi, tüm iş akışlarının küresel kilit sırası, deadlock algılama/transaction retry politikası ve performans etkisi test edilmemiştir.

## Veri sahipliği, tenant ve transaction

- Ortak PostgreSQL DB/schema, ortak tablo yazma sahipliği anlamına gelmez. Modülün kendi tablolarını yazması mimari karardır; spike, tüm production tablo yazma yolları için bu sahipliği kanıtlamaz.
- Tenant'a ait sorgular doğrulanmış `organization_id` kapsamını taşır. User global kimliktir; rol ve yetki Membership'ten gelir.
- Project→Task, Task→assignee Membership, Comment→Task/author Membership bileşik organization_id ilişkileriyle korunur. Activity tenant scope taşır; AuditRecord Tenant veya GlobalSecurity scope'unda sınıflandırılır.
- Membership `(organization_id,user_id)` çifti tekildir ve revoked kayıt yeniden davette yeniden etkinleştirilir. Her organizasyonda tam bir aktif Owner uygulama transaction protokolüyle korunur; DB tek-owner kısıtı en fazla bir Owner sağlar.
- Phase 1–4 testleri seçili Membership/Task/Audit/Outbox transaction'larını, Owner transferi ve Invitation kabulü transaction/race senaryolarını, tenant ilişkilerini ve Outbox teslimat davranışını doğrulamıştır. Organization oluşturma+ilk Owner ve tüm domain transaction akışları doğrulanmış değildir. Test kapsamı [Evidence Matrix](validation/evidence-matrix.md) içinde listelenir.
- RLS MVP için zorunlu değildir. Uygulama yetkilendirmesi, tenant-aware sorgular ve bileşik DB kısıtları temel korumalardır.

### Tek scoped DbContext — MVP kararı

1. **Modül başına DbContext, ortak connection/transaction:** Modülün EF Core modeli ayrışır; ancak coordinator'ın her context'i aynı açık connection/transaction'a katması, SaveChanges ve rollback yaşam döngülerini yönetmesi gerekir. Bu alternatif spike'ta denenmemiştir ve MVP yönü olarak seçilmemiştir.
2. **Tek DbContext, modül bazlı eşleme ve repository yüzeyi — seçilen:** Tek scoped context/connection, cross-module transaction ve rollback'i basitleştirir. Merkezi model başka modüllerin tablolarına erişimi kolaylaştırabileceği için context yalnızca Persistence içinde kalmalı; eşlemeler ve yazma adaptörleri sahip modüle göre düzenlenmeli ve gerçek solution üzerinde architecture testleriyle denetlenmelidir.

Architecture Validation seçili Organization/Membership, Work Management, Audit ve Outbox yazımlarının tek scoped DbContext ile tek PostgreSQL transaction'ında commit/rollback olabildiğini göstermiştir. Bu, MVP seçimini destekleyen kanıttır; migration evrimi, tüm modül tablo yazma sahipliği ve production kullanımı kanıtlanmış değildir. [ADR-004](adr/ADR-004-data-ownership-and-tenancy.md) ve [Evidence Matrix](validation/evidence-matrix.md) kapsam sınırlarını kaydeder.

## REST/OpenAPI

REST/OpenAPI, Web Client ve API Host arasındaki sözleşmedir. Endpoint'ler organizasyon, davet, üyelik, proje ve görev kaynaklarını ifade eder; archive/reactivate/revoke gibi domain geçişleri OpenAPI'de açıklanır. API endpoint'leri workflow'u çağırır, iş akışını kendi içinde uygulamaz. API versiyonlaması, TypeScript tip üretimi ve hata biçimi açıktır. Browser MVP session yönü Proposed ADR-008'de tanımlanmıştır; uygulama ve deployment-origin davranışı doğrulanmalıdır.

## Worker ve Outbox

BackgroundService'ın API Host ile aynı process içinde production yaşam döngüsü bu spike'ta çalıştırılmamıştır. Phase 4, kaynak değişikliği/Audit/Outbox atomikliğini, commit öncesi claim edilememeyi, PostgreSQL `SKIP LOCKED` claim'i, lease recovery, retry/backoff, terminal Failed kaydı ve DB consumer idempotency'sini fake provider ile doğrulamıştır. Teslimat at-least-once'dur; exactly-once iddiası yoktur. Gerçek provider, hosted worker startup/shutdown/polling, uzun publish için lease renewal ve Failed mesajların operatör yönetimi açık konudur.

## Quality Attributes

| Nitelik | Senaryo ve mimari yanıt |
|---|---|
| Güvenlik | Org A üyeleriyle Org B Project/Task/Comment okumaları ve komutları test edilmiş tenant contract'larında reddedilir/not-found döner; bileşik FK'ler cross-tenant ilişki yazımını engeller. Gerçek authentication principal binding, API authorization ve RLS test edilmemiştir. |
| Test edilebilirlik | Build ve 36 testin son kayıtlı sonucu [architecture-validation README](../../architecture-validation/README.md)'de yer alır: 32 PostgreSQL entegrasyon, 4 architecture testi. Revoke rollback/concurrency, authorization concurrency, tenant izolasyonu ve Outbox davranışları seçili akışlarda doğrulanmıştır. Bu reconciliation sırasında sonuç yeniden çalıştırılmamıştır. |
| Sürdürülebilirlik | Architecture testleri Domain'in EF Core/ASP.NET Core/Npgsql referanslarını ve seçili module/Orchestration assembly'lerinin Persistence/ORM referanslarını sınırlar. Bunlar tam Clean/Onion veya bütün module dependency graph ispatı değildir; ayrıntı ve dar Accepted kapsamı [ADR-003](adr/ADR-003-dependency-rules.md)'te tanımlanır. |
| Performans | Büyük organizasyonda Task listesi tenant/proje kapsamıyla sayfalanır; p95 ve veri hacmi hedefleri henüz belirlenmemiştir. |
| Güvenilirlik | Phase 4 fake provider ile at-least-once Outbox claim, lease sonrası tekrar deneme, exponential backoff, terminal Failed state ve idempotent DB consumer senaryolarını doğrular. Gerçek provider, hosted BackgroundService yaşam döngüsü, lease renewal ve operasyonel Failed yönetimi doğrulanmamıştır. |

## Açık kararlar ve riskler

- Authentication credential/session implementation and authenticated User → Organization Membership resolution are not implemented. HttpOnly cookie + ASP.NET Core Identity is the Proposed browser MVP design in [ADR-008](adr/ADR-008-authentication-and-session.md); cookie flags, antiforgery and production identity resolution need functional validation.
- Production HTTP/API authorization, REST versioning and OpenAPI-to-TypeScript code generation remain open.
- BackgroundService production lifecycle (startup, polling, graceful shutdown, restart), separate process criteria, external email/provider choice and provider idempotency/timeout behavior remain open.
- Outbox mechanics are spike-tested, but production observability (structured logs, EventId/ClaimId/correlation ID, metrics, traces, SLO/alerts), lease renewal, terminal Failed message review/replay and retention remain open.
- PostgreSQL RLS is not used or tested; decide whether it is needed as defense-in-depth after trusted tenant context and the complete production query surface exist.
- Multiple DbContext/shared transaction was not experimentally compared and is not the MVP direction. The chosen single scoped DbContext still needs production migration/model review and enforcement of module-owned write surfaces.
- Global lock ordering, deadlock/retry behavior, membership-removal volume limits, performance/load targets and p95 remain unvalidated.
- Data retention, audit/activity retention, user/organization deletion, export, legal holds and data-region requirements remain open. No external Identity Provider is included in the MVP direction.

## Belgeler

- [System Context](c4/system-context.md)
- [Container](c4/container.md)
- [Work Management Components](c4/work-management-components.md)
- [Module Boundaries](module-boundaries.md)
- [Dependency Rules](dependency-rules.md)
- [Technical Foundation: Solution Structure](technical-foundation/solution-structure.md)
- [Technical Foundation: Project Dependencies](technical-foundation/project-dependencies.md)
- [Technical Foundation: Authentication](technical-foundation/authentication.md)
- [Architecture Validation Evidence Matrix](validation/evidence-matrix.md)
- ADR'ler: [001](adr/ADR-001-architecture-style.md), [002](adr/ADR-002-module-boundaries-and-communication.md), [003](adr/ADR-003-dependency-rules.md), [004](adr/ADR-004-data-ownership-and-tenancy.md), [005](adr/ADR-005-outbox-and-background-worker.md), [006](adr/ADR-006-api-contract.md), [007](adr/ADR-007-technology-stack.md), [008](adr/ADR-008-authentication-and-session.md)

