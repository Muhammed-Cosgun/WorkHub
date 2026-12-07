# C4 Level 2 — Container

Container seviyesi kullanıcı tarafından çalıştırılan uygulamaları ve veri depolarını gösterir. Background worker ayrı logical project/sorumluluktur; MVP'de API ile **aynı process ve deployment** içinde başlar, ayrı mikroservis veya ayrı process değildir.

```mermaid
flowchart LR
    USER["Owner / Admin / Member"]
    WEB["WorkHub Web Client<br/>React + TypeScript SPA"]

    subgraph PROCESS["WorkHub backend process — MVP deployment unit"]
        API["ASP.NET Core API Host<br/>REST/OpenAPI; HTTP transport and composition root"]
        APP["Modular Monolith application<br/>Application Orchestration + bounded-context modules + Persistence assembly"]
        WORKER["WorkHub.Background logical project<br/>BackgroundService component in same process"]
        API --> APP
        WORKER -->|"Outbox public dispatch contract"| APP
    end

    DB[("PostgreSQL<br/>shared database and schema")]
    EMAIL["External Email Provider<br/>provider TBD"]

    USER --> WEB
    WEB -->|"HTTPS / REST"| API
    APP -->|"single scoped WorkHubDbContext; module-owned mappings"| DB
    WORKER -->|"provider port"| EMAIL
```

The backend is one runtime/deployment container initially; Persistence and Background are project/assembly boundaries, not separate runtime containers. The API composition root registers Persistence but endpoint code does not access it. The worker uses the Outbox Application contract and does not reference Persistence implementation types. Web Client static hosting is not selected. Email provider is external and TBD; no external Identity Provider is included.

