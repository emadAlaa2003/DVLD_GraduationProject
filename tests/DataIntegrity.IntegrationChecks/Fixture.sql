CREATE TABLE dbo.People (PersonID int PRIMARY KEY);
CREATE TABLE dbo.Users (UserID int PRIMARY KEY);
CREATE TABLE dbo.Drivers (DriverID int PRIMARY KEY, PersonID int NOT NULL REFERENCES dbo.People(PersonID));
CREATE TABLE dbo.ApplicationTypes (ApplicationTypeID int PRIMARY KEY, ApplicationTypeTitle nvarchar(150) NOT NULL, ApplicationFees smallmoney NOT NULL);
CREATE TABLE dbo.Applications (
    ApplicationID int IDENTITY PRIMARY KEY, ApplicantPersonID int NOT NULL REFERENCES dbo.People(PersonID),
    ApplicationDate datetime NOT NULL, ApplicationTypeID int NOT NULL REFERENCES dbo.ApplicationTypes(ApplicationTypeID),
    ApplicationStatus tinyint NOT NULL, LastStatusDate datetime NOT NULL, PaidFees smallmoney NOT NULL,
    CreatedByUserID int NOT NULL REFERENCES dbo.Users(UserID));
CREATE TABLE dbo.Licenses (
    LicenseID int IDENTITY PRIMARY KEY, ApplicationID int NOT NULL REFERENCES dbo.Applications(ApplicationID),
    DriverID int NOT NULL REFERENCES dbo.Drivers(DriverID), LicenseClass int NOT NULL,
    IssueDate datetime NOT NULL, ExpirationDate datetime NOT NULL, Notes nvarchar(500) NULL,
    PaidFees smallmoney NOT NULL, IsActive bit NOT NULL, IssueReason tinyint NOT NULL,
    CreatedByUserID int NOT NULL REFERENCES dbo.Users(UserID));
CREATE TABLE dbo.KnowledgeDocuments (DocumentID int PRIMARY KEY);
CREATE TABLE dbo.QuestionBank (
    QuestionID int IDENTITY PRIMARY KEY, QuestionText nvarchar(1000) NOT NULL,
    QuestionType nvarchar(20) NOT NULL, OptionA nvarchar(500) NOT NULL, OptionB nvarchar(500) NOT NULL,
    OptionC nvarchar(500) NULL, OptionD nvarchar(500) NULL, CorrectOption char(1) NOT NULL,
    Explanation nvarchar(2000) NULL, SourceDocumentID int NULL REFERENCES dbo.KnowledgeDocuments(DocumentID),
    SourcePageNumber int NULL, SourceEvidence nvarchar(4000) NULL, SourceChunkIndex int NULL,
    ReviewStatus nvarchar(20) NOT NULL DEFAULT 'Draft', CreatedAt datetime2 NOT NULL DEFAULT SYSDATETIME(),
    IsActive bit NOT NULL DEFAULT 1);
CREATE TABLE dbo.QuestionGenerationJobs (
    QuestionGenerationJobID int PRIMARY KEY, Status nvarchar(20) NOT NULL,
    FinishedAt datetime2 NULL, GeneratedQuestionsCount int NOT NULL DEFAULT 0, ErrorMessage nvarchar(2000) NULL);
INSERT dbo.People VALUES(1);
INSERT dbo.Users VALUES(1);
INSERT dbo.Drivers VALUES(1,1);
INSERT dbo.ApplicationTypes VALUES (1,N'First',15),(2,N'Renew',7),(3,N'Lost',10),(4,N'Damaged',5);
INSERT dbo.KnowledgeDocuments VALUES(1);
INSERT dbo.QuestionGenerationJobs(QuestionGenerationJobID,Status) VALUES(1,N'Processing');
