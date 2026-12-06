-- Minimal original-table contracts for integration checks in a disposable database only.
CREATE TABLE dbo.People (PersonID int IDENTITY PRIMARY KEY, NationalNo nvarchar(30) NOT NULL UNIQUE);
CREATE TABLE dbo.Users (UserID int PRIMARY KEY);
INSERT dbo.Users VALUES (1);
CREATE TABLE dbo.Applications (ApplicationID int IDENTITY PRIMARY KEY, ApplicantPersonID int NOT NULL REFERENCES dbo.People(PersonID), ApplicationStatus tinyint NOT NULL);
CREATE TABLE dbo.LocalDrivingLicenseApplications (LocalDrivingLicenseApplicationID int IDENTITY PRIMARY KEY, ApplicationID int NOT NULL REFERENCES dbo.Applications(ApplicationID));
CREATE TABLE dbo.TestAppointments (TestAppointmentID int IDENTITY PRIMARY KEY, LocalDrivingLicenseApplicationID int NOT NULL REFERENCES dbo.LocalDrivingLicenseApplications(LocalDrivingLicenseApplicationID), TestTypeID int NOT NULL, AppointmentDate datetime NOT NULL, IsLocked bit NOT NULL, CreatedByUserID int NOT NULL REFERENCES dbo.Users(UserID));
CREATE TABLE dbo.Tests (TestID int IDENTITY PRIMARY KEY, TestAppointmentID int NOT NULL REFERENCES dbo.TestAppointments(TestAppointmentID), TestResult bit NOT NULL, Notes nvarchar(500) NULL, CreatedByUserID int NOT NULL REFERENCES dbo.Users(UserID));
CREATE TABLE dbo.KnowledgeDocuments (DocumentID int PRIMARY KEY, OriginalFileName nvarchar(200) NOT NULL, StoredFileName nvarchar(200) NOT NULL, FilePath nvarchar(500) NOT NULL, FileSizeBytes bigint NOT NULL, ProcessingStatus nvarchar(20) NOT NULL, TotalPages int NULL, ChunkCount int NOT NULL, UploadedAt datetime2 NOT NULL, ProcessedAt datetime2 NULL, ErrorMessage nvarchar(1000) NULL, IsActive bit NOT NULL);
INSERT dbo.KnowledgeDocuments VALUES
(1,N'one.pdf',N'one.pdf',N'fixture-one.pdf',100,N'Ready',1,1,SYSUTCDATETIME(),SYSUTCDATETIME(),NULL,1),
(2,N'two.pdf',N'two.pdf',N'fixture-two.pdf',100,N'Ready',1,1,SYSUTCDATETIME(),SYSUTCDATETIME(),NULL,1),
(3,N'inactive.pdf',N'inactive.pdf',N'fixture-inactive.pdf',100,N'Ready',1,1,SYSUTCDATETIME(),SYSUTCDATETIME(),NULL,0),
(4,N'pending.pdf',N'pending.pdf',N'fixture-pending.pdf',100,N'Pending',1,0,SYSUTCDATETIME(),NULL,NULL,1);
CREATE TABLE dbo.QuestionBank (QuestionID int IDENTITY PRIMARY KEY, QuestionType nvarchar(20) NOT NULL, QuestionText nvarchar(1000) NOT NULL, OptionA nvarchar(500) NOT NULL, OptionB nvarchar(500) NOT NULL, OptionC nvarchar(500) NULL, OptionD nvarchar(500) NULL, CorrectOption char(1) NOT NULL, Explanation nvarchar(2000) NULL, SourceDocumentID int NULL, SourcePageNumber int NULL, ReviewStatus nvarchar(20) NOT NULL, IsActive bit NOT NULL);
INSERT dbo.QuestionBank (QuestionType,QuestionText,OptionA,OptionB,OptionC,OptionD,CorrectOption,SourceDocumentID,SourcePageNumber,ReviewStatus,IsActive) VALUES
(N'MultipleChoice',N'One MC1',N'A',N'B',N'C',N'D','A',1,1,N'Approved',1),
(N'MultipleChoice',N'One MC2',N'A',N'B',N'C',N'D','B',1,1,N'Approved',1),
(N'TrueFalse',N'One TF',N'True',N'False',NULL,NULL,'A',1,1,N'Approved',1),
(N'MultipleChoice',N'Two MC',N'A',N'B',N'C',N'D','C',2,1,N'Approved',1),
(N'TrueFalse',N'Two TF',N'True',N'False',NULL,NULL,'B',2,1,N'Approved',1),
(N'MultipleChoice',N'Draft',N'A',N'B',N'C',N'D','A',1,1,N'Draft',1),
(N'MultipleChoice',N'Inactive',N'A',N'B',N'C',N'D','A',1,1,N'Approved',0),
(N'MultipleChoice',N'Malformed',N'A',N'B',NULL,NULL,'A',1,1,N'Approved',1);
