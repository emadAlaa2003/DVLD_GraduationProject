using System.Data;
using System.Text.RegularExpressions;
using DVLD_Buisness;
using DVLD_DataAccess;
using Microsoft.Data.SqlClient;

// Integration checks invoke the real Business and DataAccess code.
// SQL is confined to a newly created, uniquely named disposable database.
internal static class Program
{
    private const string Prefix = "DVLD_IntegrityChecks_";
    private static string _cs = "";
    private static int _passed;

    public static async Task<int> Main()
    {
        string? original = Environment.GetEnvironmentVariable("DVLD_CONNECTION_STRING");
        string? source = string.IsNullOrWhiteSpace(original)
            ? Environment.GetEnvironmentVariable("DVLD_CONNECTION_STRING", EnvironmentVariableTarget.User)
            : original;
        if (string.IsNullOrWhiteSpace(source))
        {
            Console.Error.WriteLine("DVLD_CONNECTION_STRING must be configured. No database was touched.");
            return 2;
        }

        string db = Prefix + Guid.NewGuid().ToString("N");
        VerifyDatabaseName(db);
        var masterBuilder = new SqlConnectionStringBuilder(source) { InitialCatalog = "master", ConnectTimeout = 10 };
        var testBuilder = new SqlConnectionStringBuilder(source) { InitialCatalog = db, ConnectTimeout = 10 };
        bool created = false;
        int result = 1;
        try
        {
            using (var master = new SqlConnection(masterBuilder.ConnectionString))
            {
                master.Open();
                using var create = new SqlCommand($"CREATE DATABASE [{db}]", master) { CommandTimeout = 60 };
                create.ExecuteNonQuery();
                created = true;
            }

            _cs = testBuilder.ConnectionString;
            Environment.SetEnvironmentVariable("DVLD_CONNECTION_STRING", _cs);
            Assert(new SqlConnectionStringBuilder(_cs).InitialCatalog == db, "database isolation guard");
            string root = FindRepositoryRoot();
            Execute(File.ReadAllText(Path.Combine(root, "tests", "DataIntegrity.IntegrationChecks", "Fixture.sql")));
            RunChecks();
            await CheckConcurrentIssue();
            Console.WriteLine($"PASS: {_passed} integration assertions in disposable database {db}.");
            result = 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Environment.SetEnvironmentVariable("DVLD_CONNECTION_STRING", original);
            SqlConnection.ClearAllPools();
            if (created)
            {
                try
                {
                    VerifyDatabaseName(db);
                    using var master = new SqlConnection(masterBuilder.ConnectionString);
                    master.Open();
                    using var drop = new SqlCommand($"ALTER DATABASE [{db}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{db}];", master) { CommandTimeout = 60 };
                    drop.ExecuteNonQuery();
                    Console.WriteLine("Disposable database removed.");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Cleanup failed for {db}: {ex.Message}");
                    result = 1;
                }
            }
        }
        return result;
    }

    private static void RunChecks()
    {
        foreach (var reason in new[] { clsLicense.enIssueReason.Renew,
                     clsLicense.enIssueReason.LostReplacement, clsLicense.enIssueReason.DamagedReplacement })
        {
            clsLicense old = SeedLicense();
            int apps = Count("Applications"), licenses = Count("Licenses");
            clsLicense successor = Issue(old, reason)!;
            Assert(successor != null && successor.LicenseID > 0 && successor.ApplicationID > 0,
                reason + " returns committed identities");
            Assert(Count("Applications") == apps + 1 && Count("Licenses") == licenses + 1,
                reason + " creates exactly one application and license");
            Assert(!Scalar<bool>("SELECT IsActive FROM Licenses WHERE LicenseID=@id", old.LicenseID)
                && !old.IsActive && successor!.IsActive, reason + " deactivates original after commit");
            Assert(Scalar<byte>("SELECT ApplicationStatus FROM Applications WHERE ApplicationID=@id", successor!.ApplicationID) == 3,
                reason + " application completed");
            Assert(successor.PaidFees == (reason == clsLicense.enIssueReason.Renew ? 20 : 0), reason + " preserves fee rules");
            if (reason != clsLicense.enIssueReason.Renew)
                Assert(successor.ExpirationDate == old.ExpirationDate && successor.Notes == old.Notes,
                    reason + " preserves original expiry and notes");
            Assert(Issue(old, reason) == null && Count("Applications") == apps + 1,
                reason + " repeated request does not create orphan application");
        }

        CheckLicenseRollback("CREATE TRIGGER dbo.FailIssue ON dbo.Licenses AFTER INSERT AS BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM inserted WHERE IssueReason<>1) THROW 51000,'Injected license insert failure',1; END;",
            "license insert failure");
        CheckLicenseRollback("CREATE TRIGGER dbo.FailIssue ON dbo.Licenses AFTER UPDATE AS BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM inserted WHERE IsActive=0) THROW 51001,'Injected deactivation failure',1; END;",
            "old license deactivation failure");

        List<clsQuestionBank> drafts = Drafts("first", "FAIL");
        Execute("CREATE TRIGGER dbo.FailDraft ON dbo.QuestionBank AFTER INSERT AS BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM inserted WHERE QuestionText=N'FAIL') THROW 51002,'Injected second question failure',1; END;");
        Reject<SqlException>(() => clsQuestionBank.AddNewQuestions(drafts, 1), "second insert failure reaches caller");
        Assert(Count("QuestionBank") == 0, "second insert failure rolls back the first draft");
        Assert(drafts.All(q => q.QuestionID == -1 && q.Mode == clsQuestionBank.enMode.AddNew), "failed batch assigns no identities");
        Assert(Scalar<string>("SELECT Status FROM QuestionGenerationJobs WHERE QuestionGenerationJobID=@id", 1) == "Processing",
            "failed draft transaction does not mark Completed");
        Execute("DROP TRIGGER dbo.FailDraft");

        Execute("CREATE TRIGGER dbo.FailComplete ON dbo.QuestionGenerationJobs AFTER UPDATE AS BEGIN SET NOCOUNT ON; THROW 51003,'Injected completion failure',1; END;");
        Reject<SqlException>(() => clsQuestionBank.AddNewQuestions(Drafts("one", "two"), 1), "job status failure reaches caller");
        Assert(Count("QuestionBank") == 0, "job status failure rolls back every draft");
        Execute("DROP TRIGGER dbo.FailComplete");
        Reject<InvalidOperationException>(() => clsQuestionBank.AddNewQuestions(Drafts("one", "two"), 999), "missing job prevents batch commit");
        Assert(Count("QuestionBank") == 0, "missing job leaves no questions");

        List<clsQuestionBank> valid = Drafts("one", "two");
        Assert(clsQuestionBank.AddNewQuestions(valid, 1) == 2 && Count("QuestionBank") == 2, "successful batch saves all drafts");
        Assert(valid.All(q => q.QuestionID > 0 && q.Mode == clsQuestionBank.enMode.Update), "successful batch publishes identities");
        Assert(Scalar<int>("SELECT GeneratedQuestionsCount FROM QuestionGenerationJobs WHERE QuestionGenerationJobID=@id", 1) == 2
            && Scalar<string>("SELECT Status FROM QuestionGenerationJobs WHERE QuestionGenerationJobID=@id", 1) == "Completed", "job completion and saved count committed with drafts");
        Assert(Scalar<int>("SELECT COUNT(*) FROM QuestionBank WHERE SourceDocumentID=@id AND SourcePageNumber=7 AND SourceChunkIndex=3 AND SourceEvidence=N'evidence' AND ReviewStatus=N'Draft' AND IsActive=1", 1) == 2,
            "batch preserves evidence, source metadata and Draft status");
        Reject<InvalidOperationException>(() => clsQuestionBank.AddNewQuestions(Drafts("duplicate job", "duplicate two"), 1), "completed job cannot save another batch");
        Assert(Count("QuestionBank") == 2, "duplicate job rollback leaves original batch intact");
        var invalid = Drafts("good", "bad");
        invalid[1].QuestionText = "";
        Reject<InvalidOperationException>(() => clsQuestionBank.AddNewQuestions(invalid), "validates whole batch before writing");
        Assert(Count("QuestionBank") == 2, "invalid draft leaves no partial rows");
        Assert(clsQuestionBank.AddNewQuestion("manual", "MultipleChoice", "A", "B", "C", "D", "A", "", null, null) > 0,
            "existing single-question API remains compatible");
    }

    private static void CheckLicenseRollback(string trigger, string description)
    {
        clsLicense old = SeedLicense();
        int apps = Count("Applications"), licenses = Count("Licenses");
        Execute(trigger);
        try
        {
            Reject<SqlException>(() => old.RenewLicense("renewed", 1), description + " reaches caller");
            Assert(Count("Applications") == apps && Count("Licenses") == licenses, description + " rolls back both inserts");
            Assert(old.IsActive && Scalar<bool>("SELECT IsActive FROM Licenses WHERE LicenseID=@id", old.LicenseID),
                description + " preserves original active license");
        }
        finally { Execute("DROP TRIGGER dbo.FailIssue"); }
    }

    private static async Task CheckConcurrentIssue()
    {
        clsLicense old = SeedLicense();
        int apps = Count("Applications"), licenses = Count("Licenses");
        var outcomes = await Task.WhenAll(
            Task.Run(() => OldLicense(old.LicenseID).RenewLicense("renewal", 1)),
            Task.Run(() => OldLicense(old.LicenseID).Replace(clsLicense.enIssueReason.LostReplacement, 1)));
        Assert(outcomes.Count(result => result != null) == 1, "concurrent renewal/replacement issues only one successor");
        Assert(Count("Applications") == apps + 1 && Count("Licenses") == licenses + 1, "concurrent loser creates no orphan rows");
    }

    private static List<clsQuestionBank> Drafts(params string[] text) => text.Select(t => new clsQuestionBank(1, 7, "evidence", 3)
    {
        QuestionText = t, QuestionType = clsQuestionBank.enQuestionType.MultipleChoice,
        OptionA = "A", OptionB = "B", OptionC = "C", OptionD = "D", CorrectOption = "A"
    }).ToList();
    private static clsLicense Issue(clsLicense old, clsLicense.enIssueReason reason) =>
        reason == clsLicense.enIssueReason.Renew ? old.RenewLicense("renewed", 1) : old.Replace(reason, 1);
    private static clsLicense OldLicense(int id) => new()
    {
        LicenseID = id, DriverID = 1, LicenseClass = 3, IsActive = true,
        DriverInfo = new clsDriver { DriverID = 1, PersonID = 1 },
        LicenseClassIfo = new clsLicenseClass { LicenseClassID = 3, DefaultValidityLength = 10, ClassFees = 20 },
        ExpirationDate = new DateTime(2026, 1, 1), Notes = "original"
    };
    private static clsLicense SeedLicense()
    {
        using var connection = Open();
        using var command = new SqlCommand(@"
            INSERT Applications(ApplicantPersonID,ApplicationDate,ApplicationTypeID,ApplicationStatus,LastStatusDate,PaidFees,CreatedByUserID)
            VALUES(1,GETDATE(),1,3,GETDATE(),15,1);
            DECLARE @applicationID int = SCOPE_IDENTITY();
            INSERT Licenses(ApplicationID,DriverID,LicenseClass,IssueDate,ExpirationDate,Notes,PaidFees,IsActive,IssueReason,CreatedByUserID)
            VALUES(@applicationID,1,3,'20200101','20260101',N'original',20,1,1,1);
            SELECT CAST(SCOPE_IDENTITY() AS int);", connection);
        return OldLicense(Convert.ToInt32(command.ExecuteScalar()));
    }
    private static int Count(string table)
    {
        if (table != "Applications" && table != "Licenses" && table != "QuestionBank") throw new ArgumentException(nameof(table));
        return Scalar<int>("SELECT COUNT(*) FROM dbo." + table + " WHERE @id=1", 1);
    }

    private static SqlConnection Open() { var c = new SqlConnection(_cs); c.Open(); return c; }
    private static void Execute(string sql, object? id = null) { using var c = Open(); using var q = new SqlCommand(sql, c) { CommandTimeout = 30 }; if (id != null) q.Parameters.AddWithValue("@id", id); q.ExecuteNonQuery(); }
    private static T Scalar<T>(string sql, object id) { using var c = Open(); using var q = new SqlCommand(sql, c); q.Parameters.AddWithValue("@id", id); return (T)Convert.ChangeType(q.ExecuteScalar()!, typeof(T)); }
    private static void Assert(bool condition, string description) { if (!condition) throw new Exception(description); _passed++; Console.WriteLine("PASS " + description); }
    private static void Reject<T>(Action action, string description) where T : Exception { try { action(); } catch (T) { Assert(true, description); return; } throw new Exception("Expected rejection: " + description); }
    private static void VerifyDatabaseName(string name) { if (!Regex.IsMatch(name, "^DVLD_IntegrityChecks_[a-f0-9]{32}$", RegexOptions.CultureInvariant)) throw new InvalidOperationException("Refusing unsafe database name."); }
    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? d = new(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Database", "Migrations", "OfficialExam_Muhannad_Migration.sql"))) return d.FullName;
        throw new DirectoryNotFoundException("Run from the repository or a child directory.");
    }
}
