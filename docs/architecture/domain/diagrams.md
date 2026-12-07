# WorkHub Domain Diagrams

Bu diyagramlar [domain sözlüğü ve modelini](README.md) ve [tutarlılık kurallarını](consistency-and-events.md) görsel olarak özetler. Mantıksal domain modelidir; fiziksel şema veya teknoloji seçimi değildir.

## ER diagramı

```mermaid
erDiagram
    USER {
        id id
        string email
        string display_name
        string account_status
    }
    ORGANIZATION {
        id id
        string name
        string lifecycle_status
    }
    MEMBERSHIP {
        id id
        id organization_id
        id user_id
        string role "Owner | Admin | Member"
        string status "Active | Revoked; never physically deleted"
    }
    INVITATION {
        id id
        id organization_id
        string invited_email
        string lifecycle_status
        id invited_by_membership_id "same organization"
    }
    PROJECT {
        id id
        id organization_id
        string name
        string status "Active | Archived; Archived is read-only"
    }
    TASK {
        id id
        id organization_id
        id project_id
        id assignee_membership_id "nullable; same organization"
        string title
        string status "Todo | InProgress | Done"
        string priority "Low | Medium | High | Urgent; default Medium"
        date due_date "nullable"
    }
    COMMENT {
        id id
        id organization_id
        id task_id
        id author_membership_id "same organization; retained after revoke"
        string body
    }
    NOTIFICATION {
        id id
        id organization_id "required"
        id recipient_membership_id "same organization"
        string kind
        boolean is_read
    }
    ACTIVITY_RECORD {
        id id
        id organization_id
        id actor_membership_id "nullable for system actor"
        string target_type
        id target_id
        string kind
        datetime occurred_at
    }
    AUDIT_RECORD {
        id id
        string scope "Tenant | GlobalSecurity"
        id organization_id "required for Tenant; null for GlobalSecurity"
        id actor_user_id "GlobalSecurity actor only; nullable"
        id actor_membership_id "Tenant actor only; nullable for system"
        string action
        string target_type
        id target_id
        datetime occurred_at
    }

    USER ||--o{ MEMBERSHIP : has
    ORGANIZATION ||--o{ MEMBERSHIP : includes
    ORGANIZATION ||--o{ INVITATION : issues
    MEMBERSHIP o|--o{ INVITATION : inviter_membership
    ORGANIZATION ||--o{ PROJECT : owns
    PROJECT ||--o{ TASK : contains
    ORGANIZATION ||--o{ TASK : tenant_scope
    MEMBERSHIP o|--o{ TASK : assignee_membership
    TASK ||--o{ COMMENT : receives
    MEMBERSHIP ||--o{ COMMENT : author_membership
    ORGANIZATION ||--o{ NOTIFICATION : scopes
    MEMBERSHIP ||--o{ NOTIFICATION : receives
    ORGANIZATION ||--o{ COMMENT : tenant_scope
    ORGANIZATION ||--o{ ACTIVITY_RECORD : scopes
    MEMBERSHIP o|--o{ ACTIVITY_RECORD : acts
    ORGANIZATION o|--o{ AUDIT_RECORD : scopes
    USER o|--o{ AUDIT_RECORD : performs
    MEMBERSHIP o|--o{ AUDIT_RECORD : tenant_actor
```

ER diyagramı her User+Organization çifti için tek Membership satırını gösterir. Revoked Membership silinmez; yeniden davet aynı satırı Member rolüyle etkinleştirir. Organization başına tam bir aktif Owner sıradan ER cardinality'siyle ifade edilemez; rol/state kuralı ve transaction invariant'ıdır. `Task` ve `Project` üzerinde tekrarlanan organization_id bileşik foreign key'lerle cross-tenant referansı engeller. Task assignee, Comment author ve tenant notification alıcısı Membership'e bağlanır; böylece tenant kapsamı ve tarihsel revoked üyelik referansı korunur. Task veya Comment yazımı sırasında Membership Active kontrol edilir; revoked referans yalnızca korunması gereken geçmiş kayıtta kalabilir.

`AUDIT_RECORD.scope=Tenant` ise organization_id zorunludur; insan aktör actor_membership_id ile aynı tenant Membership'ine bağlanır (sistem aktörü bu alanı boş bırakabilir) ve actor_user_id boştur. `GlobalSecurity` ise organization_id ve actor_membership_id boştur; global actor varsa actor_user_id kullanılır. Bu XOR kuralı ER ilişkisindeki opsiyonellikten ibaret değildir ve kalıcı doğrulama gerektirir. Membership `(organization_id,id)` anahtarı, Project `(organization_id,id)` anahtarı; Task→Project, Task→assignee Membership, Comment→Task ve Comment→author Membership ilişkileri aynı organization_id'yi içeren bileşik FK ile korunur. Proje üyeliği kasıtlı olarak yoktur.

## Aggregate ve referans diyagramı

Her `Aggregate Root` etiketi ayrı bir aggregate sınırıdır; aynı bounded context subgraph'inde bulunmaları aynı aggregate oldukları anlamına gelmez. Kesikli oklar aggregate/module referansı veya contract'tir. Kalın oklar aynı transaction'da koordine edilen akışları gösterir.

```mermaid
flowchart LR
    subgraph Identity["Identity & Access"]
        U["User<br/>Aggregate Root"]
    end

    subgraph OrgContext["Organization & Membership"]
        O["Organization<br/>Aggregate Root"]
        M["Membership<br/>Aggregate Root"]
        I["Invitation<br/>Aggregate Root"]
    end

    subgraph Work["Project & Work Management"]
        P["Project<br/>Aggregate Root"]
        T["Task<br/>Aggregate Root"]
    end

    subgraph Collab["Collaboration"]
        C["Comment<br/>Entity + Aggregate Root"]
        N["Notification<br/>Aggregate Root"]
        A["Activity<br/>Append-only record / read model"]
    end

    subgraph AuditContext["Audit"]
        AU["Audit<br/>Append-only record"]
    end

    O -.->|"organizationId reference"| M
    U -.->|"userId reference"| M
    O -.->|"organizationId reference"| I
    M -.->|"inviter Membership; same org"| I
    U -.->|"accepting account; invitation email match"| I
    O -.->|"organizationId reference"| P
    P -.->|"projectId; separate aggregate"| T
    M -.->|"optional assignee; same tenant"| T
    T -.->|"taskId reference; separate aggregate"| C
    M -.->|"author Membership reference"| C
    M -.->|"recipient Membership; same tenant"| N
    M -.->|"actor Membership"| A
    M -.->|"Membership event via Outbox after commit"| A
    M -.->|"Tenant Audit actor Membership"| AU
    U -.->|"GlobalSecurity actor identity"| AU

    O ==>|"create + first Owner Membership, one transaction"| M
    I ==>|"accept + create/reactivate Membership, one transaction"| M
    O ==>|"lock Organization; transfer Owner to active member; old Owner becomes Admin"| M
    M ==>|"revoke + clear open Task assignments + Audit"| T
    O ==>|"Audit write contract; same transaction"| AU
    I ==>|"Audit write contract; same transaction"| AU
    M ==>|"Audit write contract; same transaction"| AU
    P ==>|"Project Audit contract; same transaction"| AU
    T ==>|"critical Task Audit contract; same transaction"| AU
    M -.->|"authorization query/contract"| P
    M -.->|"active member validation"| T
    T -.->|"Outbox; publish after commit"| N
    T -.->|"Outbox; publish after commit"| A
```

Owner transfer kilitlenen Organization altında iki ayrı Membership root'unun rolünü tek transaction'da değiştirir. Diyagramdaki ok Membership kayıtlarının aggregate içinde gömülü olduğunu değil, use case koordinasyonunu anlatır.

## Bounded Context Context Map

```mermaid
flowchart LR
    IAM["Identity & Access<br/>User, email/password authentication"]
    ORG["Organization & Membership<br/>Organization, Membership, Invitation, roles"]
    WORK["Project & Work Management<br/>Project, Task, fixed workflow"]
    COL["Collaboration<br/>Comment, in-app Notification, Activity read model"]
    AUD["Audit<br/>Restricted append-only audit records"]
    OUTBOX["Outbox delivery<br/>Publish only after commit"]

    IAM -->|"global User identity contract"| ORG
    IAM -->|"authenticated actor identity"| WORK
    IAM -->|"authenticated actor / recipient identity"| COL
    ORG -->|"active membership and role query/command contract"| WORK
    ORG -->|"write message in source transaction"| OUTBOX
    WORK -->|"write message in source transaction"| OUTBOX
    OUTBOX -->|"publish after successful commit"| COL
    IAM -->|"global security Audit write contract; same transaction"| AUD
    ORG -->|"tenant management Audit write contract; same transaction"| AUD
    WORK -->|"project/task Audit write contract; same transaction"| AUD
```

Context dependencies are logical contracts within one modular monolith. They do not authorize direct cross-module table access. Senkron query/command ve Audit write ilişkileri invariant veya audit zorunluluğu içindir; Integration Event'ler yalnızca Outbox üzerinden commit sonrası yayımlanır ve bildirim/activity gibi türetilmiş işleri besler.

