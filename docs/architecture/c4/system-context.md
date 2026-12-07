# C4 Level 1 — System Context

Bu diyagram WorkHub sınırını, kullanıcı rollerini ve bilinen dış entegrasyonu gösterir. API, worker, modül veya veritabanı ayrıntıları bu seviyede gösterilmez.

```mermaid
flowchart LR
    OWNER["Organization Owner"]
    ADMIN["Organization Admin"]
    MEMBER["Organization Member"]
    WORKHUB["WorkHub SaaS"]
    EMAIL["External Email Provider<br/>provider TBD"]

    OWNER -->|"organizasyon, proje ve ekip yönetimi"| WORKHUB
    ADMIN -->|"davet ve proje yönetimi"| WORKHUB
    MEMBER -->|"görev, atama, yorum ve bildirimler"| WORKHUB
    WORKHUB -->|"davet ve hesap e-postaları"| EMAIL
```

Email Provider davet/hesap e-postası teslimatı için dış sistem varsayımıdır; sağlayıcı ve kesin kapsam açık karardır. Authentication e-posta/paroladır. Henüz kullanılmayan bir harici Identity Provider gösterilmemiştir.

