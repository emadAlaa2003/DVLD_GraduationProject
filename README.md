# DVLD — Driving Vehicle Licensing Department System

DVLD is a Computer Systems Engineering graduation project for managing **driving licence administration and related citizen records**. It connects an employee desktop application, a citizen Android application, and a separate official examination client through shared business logic, SQL Server, an ASP.NET Core API, and document-based AI services.

The project follows a licence application through scheduling, preparation, examination, and result recording. It does **not** implement a complete vehicle registration, ownership, or mechanical inspection platform.

**Navigation:** [Highlights](#project-highlights) · [Workflow](#main-workflow) · [Architecture](#system-architecture) · [Technology stack](#technology-stack) · [Setup](#installation-and-configuration) · [Testing](#testing-and-evaluation) · [Limitations](#current-limitations)

## Project highlights

| Component | Implemented responsibilities |
|---|---|
| **Employee desktop** | People and employee account management; licence applications and drivers; first issue, renewal, replacement, detention/release, and international licences; test scheduling and results; citizen mobile accounts; document management; question-bank review and AI draft generation. |
| **Citizen Android** | Citizen sign-in; dashboard; personal local and international licence records; application and appointment tracking; practice examinations and result review; traffic knowledge assistant. |
| **Official examination** | Separate Windows examination client; configurable policy; appointment eligibility; attempt and question snapshots; saved answers; server-side grading; result recording; appointment locking; attempt-resume logic. |
| **AI services** | PDF text extraction and Arabic reconstruction; page-aware chunking; embeddings; Qdrant vector retrieval; reranking; referenced RAG answers; structured question drafts; deterministic validation and human review. |

The citizen application displays existing records. Online application submission, payment, and appointment rescheduling are outside the current mobile scope. The national number in the official examination client locates an eligible appointment; personal identity verification remains a supervised procedure at the examination centre.

## Main workflow

1. An employee creates a local driving licence application, records preceding requirements, and schedules the required tests.
2. The citizen views personal records and practises using the Android application. Practice results do not create an official test record or lock an appointment.
3. At the examination centre, the candidate uses the separate official examination client. The server checks eligibility and starts or resumes an eligible attempt.
4. The client saves answer selections and receives acknowledgements. On submission, the server grades the saved question and answer snapshots.
5. The official result is recorded in SQL Server, the appointment is locked, and the attempt is finalized. The employee can then view the result through the related appointment.

## System architecture

```mermaid
flowchart TB
 E["Employee WinForms"] -->|Administration| B["Business"]
 B --> DA["DataAccess"] --> SQL[(SQL Server)]
 E -->|Documents, generation, polling| API["ASP.NET Core API"]
 M["Citizen Android"] --> API
 X["Official Exam Client"] --> API
 API --> B
 API --> AI["DVLD.AI"]
 API --> PDF["PDF files on API server disk"]
 AI --> O["Ollama: LLM + Embeddings"]
 AI --> Q["Qdrant: Vector Store"]
 AI --> RR["Local Reranker"]
```

- Employee administrative operations use **Business → DataAccess → SQL Server** directly.
- Employee document upload, question generation, and job monitoring use API endpoints. Not every employee operation passes through the API.
- Android and the official examination client communicate with the API; neither connects directly to SQL Server.
- The API uses shared Business/DataAccess libraries and orchestrates AI utilities. Application code calls Qdrant and the local reranking service separately.
- SQL Server, PDF file storage, and Qdrant have different responsibilities and must be considered separately during backup and recovery.

## Technology stack

Versions below reflect checked-in project configuration, not recommendations to upgrade dependencies.

| Area | Technology / configuration |
|---|---|
| Employee and official desktop | C#, Windows Forms, .NET Framework 4.8 |
| Backend | ASP.NET Core Web API, .NET 10 |
| Shared Business / DataAccess | C#, multi-targeted `net48;net10.0` |
| Database access | ADO.NET, Microsoft.Data.SqlClient 6.1.6 |
| Relational database | Microsoft SQL Server |
| Android | Java source level 11, XML layouts; compile/target SDK 36, minimum SDK 26 |
| Android build/networking | Android Gradle Plugin 8.13.2, Gradle 8.13, Retrofit 3.0.0, OkHttp 4.12.0, Gson 2.14.0 |
| PDF processing | PdfPig 0.1.16 |
| Local AI runtime | Ollama; `qwen3:1.7b` |
| Embedding model | `qwen3-embedding:0.6b`; 1,024 dimensions |
| Vector database | Qdrant; collection `dvld_knowledge`, Cosine distance, gRPC port 6334 |
| Reranking | Separate local HTTP service at `localhost:8081/rerank` |

The Business and DataAccess projects target both `net48` and `net10.0` where applicable, allowing the desktop application and API to share domain logic. An OpenAI package reference exists, but the documented inference paths use local Ollama. No model fine-tuning is performed. The reranker **server implementation is not included** in this repository.

## Repository structure

```text
DVLD/                    Employee Windows Forms application and solution
DVLD.Api/                API controllers, authentication, and background workers
DVLD_Buisness/           Shared business objects and operation rules
DVLD_DataAccess/         SQL queries, persistence, and transactions
DVLD.Mobile/             Citizen Android application and JVM tests
DVLD.OfficialExam/       Separate official examination client
DVLD.AI/                 PDF processing, embeddings, Qdrant, RAG, and generation
Database/Migrations/     Incremental SQL migrations
tests/                   Examination and data-integrity integration checks
docs/                    Project documentation and supporting material
```

The directory spelling `DVLD_Buisness` is intentional and matches the repository. This README describes the merged project baseline on the default `main` branch, at commit `44fd4812028228a18436db53f4e4df41a719c2ce`.

## Document-based AI

### Traffic knowledge assistant (RAG)

The document workflow is:

**PDF → text extraction → Arabic text reconstruction → page-aware chunks → embeddings → Qdrant.**

For a citizen question, the application generates a query embedding and retrieves eight candidates. SQL eligibility filtering keeps passages from active, ready documents. A local reranker reorders the candidates, and up to five passages are passed to the language model. Ollama generates an answer with document, page, and chunk references.

References and reranking scores do not guarantee factual correctness. Empty eligible context produces an insufficient-source response; dependency failures are not silently treated as successful retrieval.

### AI-assisted question generation

The question-generation workflow is:

**Document selection → source passage selection → Ollama JSON generation → structure and evidence validation → duplicate checks → SQL Draft persistence → employee review → approval.**

The requested question count may differ from the accepted and persisted draft count. The job field `GeneratedQuestionsCount` records the generated count. Approval and `IsActive` are separate states; editing question content returns it to Draft.

AI-generated questions remain drafts until reviewed by an employee. The official examination uses deterministic server-side grading, not an LLM.

## Data model and integrity

Administrative records include `People`, `Users`, `Drivers`, `Applications`, `LocalDrivingLicenseApplications`, `Licenses`, `TestAppointments`, and `Tests`.

Knowledge and examination records include `MobileUsers`, `KnowledgeDocuments`, `QuestionBank`, `QuestionGenerationJobs`, `OfficialExamSettings`, `OfficialExamAttempts`, and `OfficialExamQuestions`.

Official attempts preserve attempt-specific question and policy snapshots. SQL constraints and transactions protect selected operations against duplicate attempts and results. Renewal and replacement use a transaction to create the successor licence and application and deactivate the original licence together. First issuance and several legacy multi-step operations use separate saves and do not have the same atomic guarantee.

The scripts under `Database/Migrations/` are incremental updates. They depend on an existing matching database schema and **do not create the complete database from scratch**.

## Installation and configuration

### Prerequisites

- Windows and Visual Studio with .NET desktop development tools and the .NET Framework 4.8 targeting pack.
- .NET 10 SDK and compatible build tools.
- SQL Server and an authorized database matching the project schema.
- Android Studio, Android SDK 36, Platform Tools, and a JDK compatible with the checked-in Android Gradle Plugin.
- Ollama, Qdrant, and a compatible local reranking service for the complete AI workflow.

### Database connection

Restore or provision the matching development database first. Review incremental migrations before applying them. Test fixtures are not complete database installers.

Set the connection string for the current PowerShell process:

```powershell
$env:DVLD_CONNECTION_STRING = "Server=<SQL_SERVER>;Database=<DATABASE_NAME>;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;"
```

`clsDataAccessSettings` reads the process environment and then the user environment. It throws an error if the setting is missing. Reopen applications after changing user-level variables. The example uses placeholders; never commit real connection strings, credentials, backups, or personal records. `TrustServerCertificate=True` is a development accommodation, not a production certificate policy.

### Build and start the API

From the repository root:

```powershell
dotnet restore .\DVLD.Api\DVLD.Api.csproj
dotnet build .\DVLD.Api\DVLD.Api.csproj --configuration Debug
dotnet dev-certs https --trust
dotnet run --project .\DVLD.Api\DVLD.Api.csproj --launch-profile https
```

Open `DVLD/DVLD.sln` in Visual Studio, restore the legacy `packages.config` dependencies, and build the employee and official examination projects. The development API profiles use HTTPS port 7077 and HTTP port 5277. OpenAPI is available at `/openapi/v1.json` in Development; Swagger UI is not configured. `/api/health` checks API liveness only.

### AI dependencies

```powershell
ollama pull qwen3-embedding:0.6b
ollama pull qwen3:1.7b
```

Provide Qdrant gRPC on `localhost:6334`. The collection must be named `dvld_knowledge`, with 1,024-dimensional vectors and Cosine distance. If it is absent, `POST /api/knowledge-documents/qdrant-collection` creates it; this is a write operation, not a read-only health check.

Provide the separate reranker service at `http://localhost:8081/rerank`. It accepts `query` and `texts` and returns `index`/`score` entries. Its server implementation and launch script are not included in this repository.

### Android development

Open `DVLD.Mobile` in Android Studio and synchronize Gradle. The current Debug configuration uses `http://127.0.0.1:5277/` with ADB reverse:

```powershell
adb devices
adb reverse tcp:5277 tcp:5277
cd DVLD.Mobile
.\gradlew.bat assembleDebug
adb install -r .\app\build\outputs\apk\debug\app-debug.apk
```

Create a citizen account through the employee application using People → `frmMobileAccount`, then use the provided credentials to sign in. This loopback HTTP configuration is for local development. Release builds require an appropriate HTTPS endpoint and reviewed network-security settings.

## Testing and evaluation

The retained results dated **6 December 2026** represent three separate evidence categories:

| Category | Result | Coverage |
|---|---:|---|
| Android JVM unit tests | **341 tests / 27 suites; 0 failures, 0 errors, 0 skipped** | Java state, mapping, and repository behavior with controlled HTTP responses. |
| Official examination integration | **47 assertions** | Direct controller, Business/DataAccess, and isolated SQL checks. |
| Data-integrity integration | **46 assertions** | Selected persistence, rollback, and concurrency behavior. |

Do not combine these counts into one test total. JVM tests are not Android device instrumentation tests. Direct controller checks are not complete live HTTP/TLS/authentication end-to-end tests. Recorded results do not automatically verify a later build or a different environment.

The retained examination screenshot showing **6/10 with a pass threshold of 5** is separate visual evidence, not an additional test count.

The integration-check projects create and delete uniquely named temporary databases and require appropriate SQL permissions. They were not rerun as part of this README update.

## Current limitations

- Scanned-image PDFs do not have OCR support; Arabic text reconstruction is heuristic.
- Background jobs use bounded in-memory queues. Saved SQL job state does not provide automatic restart-safe requeueing.
- Real-device interruption/recovery and complete live HTTP end-to-end workflows need additional retained verification.
- Citizen record endpoints use cookie authentication and ownership checks, but document, question-bank, and official-examination API routes still require authorization review. The current `EmployeeApi` policy does not provide employee API login.
- Legacy employee password handling and local remember-me storage, as well as citizen temporary-password generation, need security improvement.
- AI references and deterministic checks do not guarantee correct answers. No scientific AI accuracy or load/performance result is claimed.
- A complete base-database installer and the reranker server are not packaged. Development transport settings are not production deployment configuration.

## Future work

Priorities include reproducible setup, employee/API authorization, secure credential handling, durable background jobs, versioned document provenance, device/network recovery testing, broader transaction coverage, OCR for scanned documents, and a human-reviewed AI evaluation dataset. Citizen online applications, payment, and appointment rescheduling remain outside the current mobile scope.

## Source-code navigation

- `DVLD/` — employee Windows Forms application and solution.
- `DVLD.Api/Controllers/` — HTTP endpoints and request handling.
- `DVLD_Buisness/` — business objects and operation rules.
- `DVLD_DataAccess/` — SQL queries, persistence, and transaction logic.
- `DVLD.Mobile/app/src/main/` — Android Java source and XML layouts.
- `DVLD.OfficialExam/` — official examination desktop client.
- `DVLD.AI/` — PDF extraction, embeddings, retrieval, chat, and question generation.
- `Database/Migrations/` — incremental database changes.
- `tests/` — isolated integration checks.

The complete Arabic project guide is maintained separately as a local defense-preparation document and is not required to build or run the public repository.

## Academic team

**Palestine Technical College — Computer Systems Engineering**

Emad Jabr · Mohanad Al-Saloul · Wissam Abu Jalmbo · Tariq Miqdad

Supervisor: Dr. Iyad Abu Hadrous
