using System.Data;
using System.Text.RegularExpressions;
using DVLD.Api.Controllers;
using DVLD_Buisness;
using DVLD_DataAccess;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

// Integration checks invoke the real API controller, Business and DataAccess code.
// SQL is confined to a newly created, uniquely named disposable database.
internal static class Program
{
    private const string Prefix = "DVLD_ExamChecks_";
    private static string _cs = "";
    private static int _personNumber;
    private static int _passed;
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OfficialExam:QuestionCount"] = "5",
            ["OfficialExam:RequiredCorrectAnswers"] = "4",
            ["OfficialExam:DurationSeconds"] = "900",
            ["OfficialExam:StartEarlyMinutes"] = "30",
            ["OfficialExam:StartLateMinutes"] = "30"
        }).Build();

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
            Execute(File.ReadAllText(Path.Combine(root, "tests", "OfficialExam.IntegrationChecks", "Fixture.sql")));
            ApplyMigration(Path.Combine(root, "Database", "Migrations", "OfficialExam_Muhannad_Migration.sql"));
            ApplyMigration(Path.Combine(root, "Database", "Migrations", "OfficialExamSettings_Migration.sql"));
            RunChecks();
            await CheckConcurrentStartAndSubmit();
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
        Assert(clsOfficialExamSettings.GetAvailableQuestionCount(1) == 3, "draft, inactive and malformed questions excluded");
        Assert(clsOfficialExamSettings.GetAvailableQuestionCount(null) == 5, "all-source eligible question count");
        Reject<ArgumentOutOfRangeException>(() => Settings(0, 1, 1).Save(1), "zero question count rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(201, 1, 1).Save(1), "over-limit question count rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(2, 3, 1).Save(1), "pass threshold above count rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(2, 0, 1).Save(1), "zero pass threshold rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(2, 1, 1, 0).Save(1), "zero duration rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(2, 1, 1, 59).Save(1), "duration below one minute rejected");
        Reject<ArgumentOutOfRangeException>(() => Settings(2, 1, 1, 86401).Save(1), "duration above one day rejected");
        Reject<InvalidOperationException>(() => Settings(4, 2, 1).Save(1), "insufficient eligible source questions rejected");
        Reject<InvalidOperationException>(() => Settings(1, 1, 3).Save(1), "inactive document rejected");
        Reject<InvalidOperationException>(() => Settings(1, 1, 4).Save(1), "pending document rejected");

        Assert(Settings(2, 1, 1, 1200).Save(1), "settings save succeeds");
        var loaded = clsOfficialExamSettings.Find();
        Assert(loaded.QuestionCount == 2 && loaded.RequiredCorrectAnswers == 1 && loaded.SourceDocumentID == 1, "settings round trip");
        Assert(loaded.DurationSeconds == 1200, "saved duration round trip");
        var databaseOnlyConfig = new ConfigurationBuilder().AddConfiguration(Config)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OfficialExam:QuestionCount"] = null,
                ["OfficialExam:RequiredCorrectAnswers"] = null,
                ["OfficialExam:DurationSeconds"] = null
            }).Build();
        var configuredCandidate = Candidate();
        Assert(new OfficialExamsController(databaseOnlyConfig).Start(
            new StartOfficialExamRequest { NationalNo = configuredCandidate.NationalNo }) is OkObjectResult,
            "saved database policy works without fallback count, threshold and duration");
        var candidate = Candidate();
        var started = Start(candidate.NationalNo);
        Assert(!started.IsResumed && started.Questions.Count == 2, "API honors saved count instead of fallback five");
        Assert((started.DeadlineAtUtc - started.StartedAtUtc).TotalSeconds == 1200,
            "API applies the saved duration to the deadline");
        Assert(Scalar<int>("SELECT RequiredCorrectAnswers FROM dbo.OfficialExamAttempts WHERE ExamAttemptID=@id", started.ExamAttemptID) == 1, "saved threshold frozen in attempt");
        Assert(Scalar<int>("SELECT COUNT(*) FROM dbo.OfficialExamQuestions WHERE ExamAttemptID=@id AND SourceDocumentID<>1", started.ExamAttemptID) == 0, "API honors selected document");
        Assert(Scalar<int>("SELECT COUNT(*) FROM dbo.OfficialExamQuestions Q JOIN dbo.QuestionBank B ON B.QuestionID=Q.QuestionID WHERE Q.ExamAttemptID=@id AND (B.ReviewStatus<>N'Approved' OR B.IsActive=0)", started.ExamAttemptID) == 0, "only approved active questions frozen");

        // A newer eligible appointment must not displace an unfinished older attempt.
        AddWrittenAppointment(candidate.LocalApplicationID);
        var resumed = Start(candidate.NationalNo);
        Assert(resumed.IsResumed && resumed.ExamAttemptID == started.ExamAttemptID, "repeat start resumes original before choosing new appointment");
        Assert(resumed.DeadlineAtUtc == started.DeadlineAtUtc && resumed.StartedAtUtc == started.StartedAtUtc, "repeat start preserves timing");
        Assert(resumed.Questions.Select(q => q.ExamQuestionID).SequenceEqual(started.Questions.Select(q => q.ExamQuestionID)), "repeat start preserves question snapshot");

        var question = started.Questions[0];
        clsOfficialExamSession.SaveAnswer(started.ExamAttemptID, question.ExamQuestionID, "A");
        Assert(Start(candidate.NationalNo).Questions.Single(q => q.ExamQuestionID == question.ExamQuestionID).SelectedOption == "A", "saved selection returned on resume");
        Execute("UPDATE dbo.TestAppointments SET AppointmentDate=DATEADD(day,-2,GETDATE()) WHERE TestAppointmentID=@id", candidate.WrittenAppointmentID);
        Assert(Start(candidate.NationalNo).ExamAttemptID == started.ExamAttemptID, "resume allowed after original start window");

        // Policy changes must affect only new attempts, never existing snapshots.
        Assert(Settings(1, 1, 2, 1980).Save(1), "new policy saved");
        Assert(Start(candidate.NationalNo).Questions.Count == 2, "resume keeps original count after settings change");
        Assert(Start(candidate.NationalNo).DeadlineAtUtc == started.DeadlineAtUtc,
            "duration changes do not extend a started exam");
        var nextCandidate = Candidate();
        var next = Start(nextCandidate.NationalNo);
        Assert((next.DeadlineAtUtc - next.StartedAtUtc).TotalSeconds == 1980,
            "a new exam uses the updated duration");
        Assert(next.Questions.Count == 1 && Scalar<int>("SELECT COUNT(*) FROM dbo.OfficialExamQuestions WHERE ExamAttemptID=@id AND SourceDocumentID=2", next.ExamAttemptID) == 1, "new attempt uses new source and count");
        clsOfficialExamSession.SubmitExam(next.ExamAttemptID);
        Assert(StartResponse(nextCandidate.NationalNo) is ConflictObjectResult, "closed-only candidate cannot restart via API");

        var stranger = Candidate();
        Reject<InvalidOperationException>(() => clsOfficialExamStart.StartForVerifiedCandidate(candidate.WrittenAppointmentID, stranger.NationalNo, 2, 1, 900, 30, 30), "wrong national number cannot resume appointment");
        Assert(StartResponse("unknown-person") is ConflictObjectResult, "unknown national number rejected by API");
        Execute("UPDATE dbo.OfficialExamAttempts SET StartedAtUtc=DATEADD(minute,-20,SYSUTCDATETIME()), DeadlineAtUtc=DATEADD(minute,-5,SYSUTCDATETIME()) WHERE ExamAttemptID=@id", started.ExamAttemptID);
        var expired = Start(candidate.NationalNo);
        Assert(expired.IsResumed && expired.DeadlineAtUtc < DateTime.UtcNow, "expired unfinished attempt resumes without extra time");
        Reject<InvalidOperationException>(() => clsOfficialExamSession.SaveAnswer(expired.ExamAttemptID, question.ExamQuestionID, "B"), "expired attempt rejects edits");
        var result = clsOfficialExamSession.SubmitExam(expired.ExamAttemptID);
        var replay = clsOfficialExamSession.SubmitExam(expired.ExamAttemptID);
        Assert(result.Status == "TimedOut" && replay.TestID == result.TestID, "expired submit is idempotent");
        Assert(Scalar<int>("SELECT COUNT(*) FROM dbo.Tests WHERE TestAppointmentID=@id", candidate.WrittenAppointmentID) == 1, "one result per submitted appointment");
        Assert(Scalar<bool>("SELECT IsLocked FROM dbo.TestAppointments WHERE TestAppointmentID=@id", candidate.WrittenAppointmentID), "submitted appointment locked");
        Reject<InvalidOperationException>(() => clsOfficialExamStart.StartForVerifiedCandidate(candidate.WrittenAppointmentID, candidate.NationalNo, 2, 1, 900, 30, 30), "closed attempt cannot restart");

        // Existing incomplete attempts can resume, but a new attempt cannot bypass its window.
        var tooLate = Candidate();
        Execute("UPDATE dbo.TestAppointments SET AppointmentDate=DATEADD(day,-2,GETDATE()) WHERE TestAppointmentID=@id", tooLate.WrittenAppointmentID);
        Assert(StartResponse(tooLate.NationalNo) is ConflictObjectResult, "new attempt outside start window rejected");
        var smallBank = Candidate();
        Execute("UPDATE dbo.OfficialExamSettings SET QuestionCount=6,RequiredCorrectAnswers=1,SourceDocumentID=NULL WHERE SettingsID=1");
        Assert(StartResponse(smallBank.NationalNo) is ConflictObjectResult, "insufficient bank rejected during actual start");
        Assert(Scalar<int>("SELECT COUNT(*) FROM dbo.OfficialExamAttempts WHERE TestAppointmentID=@id", smallBank.WrittenAppointmentID) == 0, "insufficient bank rolls back new attempt");
        Assert(Settings(2, 1, null).Save(1), "all-source policy saved");
    }

    private static async Task CheckConcurrentStartAndSubmit()
    {
        // Repeated starts contend on the same real SQL appointment.
        var candidate = Candidate();
        var starts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Start(candidate.NationalNo))));
        Assert(starts.Select(s => s.ExamAttemptID).Distinct().Count() == 1, "concurrent starts create one shared attempt");
        long attemptID = starts[0].ExamAttemptID;
        var tasks = Enumerable.Range(0, 8).Select(i => Task.Run(() =>
        {
            if (i % 2 == 0)
            {
                IActionResult outcome = StartResponse(candidate.NationalNo);
                if (outcome is not OkObjectResult && outcome is not ConflictObjectResult)
                    throw new Exception("Unexpected start outcome during submit race.");
            }
            else clsOfficialExamSession.SubmitExam(attemptID);
        }));
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(45));
        Assert(Scalar<int>("SELECT COUNT(*) FROM dbo.Tests WHERE TestAppointmentID=@id", candidate.WrittenAppointmentID) == 1, "concurrent start and submit finishes once without deadlock");
    }

    private static clsOfficialExamSettings Settings(int count, int pass, int? document, int durationSeconds = 900) => new() { QuestionCount = count, RequiredCorrectAnswers = pass, SourceDocumentID = document, DurationSeconds = durationSeconds };
    private static IActionResult StartResponse(string nationalNo) => new OfficialExamsController(Config).Start(new StartOfficialExamRequest { NationalNo = nationalNo });
    private static clsOfficialExamStart.StartResult Start(string nationalNo)
    {
        var response = StartResponse(nationalNo);
        if (response is OkObjectResult { Value: clsOfficialExamStart.StartResult result }) return result;
        throw new Exception($"Expected successful start; received {response.GetType().Name}.");
    }
    private static (string NationalNo, int WrittenAppointmentID, int LocalApplicationID) Candidate()
    {
        string number = "CHECK-" + Interlocked.Increment(ref _personNumber);
        using var connection = Open();
        using var command = new SqlCommand(@"
INSERT dbo.People(NationalNo) VALUES(@national); DECLARE @person int=SCOPE_IDENTITY();
INSERT dbo.Applications(ApplicantPersonID,ApplicationStatus) VALUES(@person,1); DECLARE @app int=SCOPE_IDENTITY();
INSERT dbo.LocalDrivingLicenseApplications(ApplicationID) VALUES(@app); DECLARE @local int=SCOPE_IDENTITY();
INSERT dbo.TestAppointments(LocalDrivingLicenseApplicationID,TestTypeID,AppointmentDate,IsLocked,CreatedByUserID) VALUES(@local,1,GETDATE(),1,1); DECLARE @vision int=SCOPE_IDENTITY();
INSERT dbo.Tests(TestAppointmentID,TestResult,Notes,CreatedByUserID) VALUES(@vision,1,N'fixture',1);
INSERT dbo.TestAppointments(LocalDrivingLicenseApplicationID,TestTypeID,AppointmentDate,IsLocked,CreatedByUserID) VALUES(@local,2,GETDATE(),0,1);
SELECT CAST(SCOPE_IDENTITY() AS int),@local;", connection);
        command.Parameters.Add("@national", SqlDbType.NVarChar, 30).Value = number;
        using var reader = command.ExecuteReader();
        reader.Read();
        return (number, reader.GetInt32(0), reader.GetInt32(1));
    }
    private static void AddWrittenAppointment(int localID) => Execute("INSERT dbo.TestAppointments(LocalDrivingLicenseApplicationID,TestTypeID,AppointmentDate,IsLocked,CreatedByUserID) VALUES(@id,2,GETDATE(),0,1)", localID);
    private static SqlConnection Open() { var c = new SqlConnection(_cs); c.Open(); return c; }
    private static void Execute(string sql, object? id = null) { using var c = Open(); using var q = new SqlCommand(sql, c) { CommandTimeout = 30 }; if (id != null) q.Parameters.AddWithValue("@id", id); q.ExecuteNonQuery(); }
    private static T Scalar<T>(string sql, object id) { using var c = Open(); using var q = new SqlCommand(sql, c); q.Parameters.AddWithValue("@id", id); return (T)Convert.ChangeType(q.ExecuteScalar()!, typeof(T)); }
    private static void Assert(bool condition, string description) { if (!condition) throw new Exception(description); _passed++; Console.WriteLine("PASS " + description); }
    private static void Reject<T>(Action action, string description) where T : Exception { try { action(); } catch (T) { Assert(true, description); return; } throw new Exception("Expected rejection: " + description); }
    private static void VerifyDatabaseName(string name) { if (!Regex.IsMatch(name, "^DVLD_ExamChecks_[a-f0-9]{32}$", RegexOptions.CultureInvariant)) throw new InvalidOperationException("Refusing unsafe database name."); }
    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? d = new(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Database", "Migrations", "OfficialExam_Muhannad_Migration.sql"))) return d.FullName;
        throw new DirectoryNotFoundException("Run from the repository or a child directory.");
    }
    private static void ApplyMigration(string path)
    {
        string script = Regex.Replace(File.ReadAllText(path), @"^\s*USE\s+\[[^\]]+\];[^\r\n]*", "", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (Regex.IsMatch(script, @"^\s*USE\b", RegexOptions.Multiline | RegexOptions.IgnoreCase)) throw new InvalidOperationException("Unrecognized USE statement in migration.");
        foreach (string batch in Regex.Split(script, @"^\s*GO\s*(?:--[^\r\n]*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) Execute(batch);
    }
}
