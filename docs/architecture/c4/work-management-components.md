# C4 Level 3 — Work Management Components

Bu diyagram yalnızca API Host içindeki Project & Work Management modülünü açar. Organization/Membership, Collaboration, Audit ve Persistence diğer modüllerin sınırlarıdır; Work Management onların Infrastructure veya EF Core modellerini kullanmaz.

```mermaid
flowchart LR
    HTTP["Work Management endpoints<br/>Presentation adapter"]
    APP["Application feature handlers<br/>Create/Archive/Reactivate Project<br/>Create/Update/Assign/Change Task<br/>List/Query Tasks"]
    DOMAIN["Domain policies and events"]
    PROJECT["Project Aggregate Root<br/>Active / Archived"]
    TASK["Task Aggregate Root<br/>Status / Priority / Membership assignee"]

    MEMBER["Organization public contract<br/>Membership authorization and lock"]
    COLLAB["Collaboration AddComment workflow<br/>external module consumer"]
    AUDIT["Audit write contract<br/>critical actions, same transaction"]
    OUTBOX["Outbox append contract<br/>same source transaction"]
    REPO["Work Management persistence adapter<br/>Project/Task repositories and EF model"]
    DB[("PostgreSQL")]

    HTTP --> APP
    APP --> DOMAIN
    DOMAIN --> PROJECT
    DOMAIN --> TASK
    APP -->|"synchronous active Membership check/lock"| MEMBER
    COLLAB -->|"synchronous Project/Task eligibility query"| APP
    APP --> AUDIT
    APP --> OUTBOX
    APP --> REPO
    REPO --> DB
    AUDIT --> DB
    OUTBOX --> DB
```

Application feature handlers may use Vertical Slice organization while domain policies remain inside Work Management. All Task/Project user mutations check the Project's Active state. Collaboration calls the Work Management public contract to verify a Comment target and its Project state; Work Management does not depend on Collaboration. Task assignment validates and locks relevant Membership records before checking their Active state. Domain Event becomes an Integration Event only through the post-commit Outbox flow.

