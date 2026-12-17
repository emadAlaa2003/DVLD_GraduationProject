using System;
using System.Data;
using Microsoft.Data.SqlClient;

namespace DVLD_DataAccess
{
    public static class clsOfficialExamSettingsData
    {
        public static bool GetSettings(
            out int questionCount,
            out int requiredCorrectAnswers,
            out int? sourceDocumentID,
            out int durationSeconds)
        {
            questionCount = 0;
            requiredCorrectAnswers = 0;
            sourceDocumentID = null;
            durationSeconds = 900;

            using (SqlConnection connection = new SqlConnection(
                clsDataAccessSettings.ConnectionString))
            using (SqlCommand command = new SqlCommand(@"
SELECT QuestionCount, RequiredCorrectAnswers, SourceDocumentID, DurationSeconds
FROM dbo.OfficialExamSettings
WHERE SettingsID = 1;", connection))
            {
                connection.Open();

                using (SqlDataReader reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                        return false;

                    questionCount = reader.GetInt32(0);
                    requiredCorrectAnswers = reader.GetInt32(1);
                    sourceDocumentID = reader.IsDBNull(2)
                        ? (int?)null
                        : reader.GetInt32(2);
                    durationSeconds = reader.GetInt32(3);

                    return true;
                }
            }
        }

        public static int GetAvailableQuestionCount(int? sourceDocumentID)
        {
            if (sourceDocumentID.HasValue && sourceDocumentID.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceDocumentID));

            // Keep the eligibility rules identical to the official exam's
            // question selection. Draft, inactive and malformed questions
            // must not make an otherwise impossible policy appear valid.
            const string query = @"
SELECT COUNT(*)
FROM dbo.QuestionBank Q
WHERE (@SourceDocumentID IS NULL OR Q.SourceDocumentID = @SourceDocumentID)
  AND Q.ReviewStatus = N'Approved'
  AND ISNULL(Q.IsActive, 1) = 1
  AND NULLIF(LTRIM(RTRIM(Q.QuestionText)), N'') IS NOT NULL
  AND NULLIF(LTRIM(RTRIM(Q.OptionA)), N'') IS NOT NULL
  AND NULLIF(LTRIM(RTRIM(Q.OptionB)), N'') IS NOT NULL
  AND
  (
      (Q.QuestionType = N'TrueFalse'
       AND Q.CorrectOption IN ('A', 'B'))
      OR
      (Q.QuestionType = N'MultipleChoice'
       AND NULLIF(LTRIM(RTRIM(Q.OptionC)), N'') IS NOT NULL
       AND NULLIF(LTRIM(RTRIM(Q.OptionD)), N'') IS NOT NULL
       AND Q.CorrectOption IN ('A', 'B', 'C', 'D'))
  );";

            using (SqlConnection connection = new SqlConnection(
                clsDataAccessSettings.ConnectionString))
            using (SqlCommand command = new SqlCommand(query, connection))
            {
                command.Parameters.Add("@SourceDocumentID", SqlDbType.Int)
                    .Value = sourceDocumentID.HasValue
                        ? (object)sourceDocumentID.Value
                        : DBNull.Value;

                connection.Open();
                return Convert.ToInt32(command.ExecuteScalar());
            }
        }

        public static bool SaveSettings(
            int questionCount,
            int requiredCorrectAnswers,
            int? sourceDocumentID,
            int updatedByUserID,
            int durationSeconds)
        {
            if (questionCount < 1 || questionCount > 200)
                throw new ArgumentOutOfRangeException(nameof(questionCount));

            if (requiredCorrectAnswers < 1 ||
                requiredCorrectAnswers > questionCount)
                throw new ArgumentOutOfRangeException(nameof(requiredCorrectAnswers));

            if (sourceDocumentID.HasValue && sourceDocumentID.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceDocumentID));

            if (updatedByUserID <= 0)
                throw new ArgumentOutOfRangeException(nameof(updatedByUserID));

            if (durationSeconds < 60 || durationSeconds > 86400)
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));

            const string query = @"
UPDATE dbo.OfficialExamSettings WITH (UPDLOCK, HOLDLOCK)
SET QuestionCount = @QuestionCount,
    RequiredCorrectAnswers = @RequiredCorrectAnswers,
    SourceDocumentID = @SourceDocumentID,
    DurationSeconds = @DurationSeconds,
    UpdatedByUserID = @UpdatedByUserID,
    UpdatedAt = SYSUTCDATETIME()
WHERE SettingsID = 1;

IF @@ROWCOUNT = 0
BEGIN
    INSERT dbo.OfficialExamSettings
        (SettingsID, QuestionCount, RequiredCorrectAnswers,
         SourceDocumentID, DurationSeconds, UpdatedByUserID, UpdatedAt)
    VALUES
        (1, @QuestionCount, @RequiredCorrectAnswers,
         @SourceDocumentID, @DurationSeconds, @UpdatedByUserID, SYSUTCDATETIME());
END;";

            using (SqlConnection connection = new SqlConnection(
                clsDataAccessSettings.ConnectionString))
            {
                connection.Open();

                // Serialize the first insert as well as subsequent updates
                // so two employees cannot create competing singleton rows.
                using (SqlTransaction transaction = connection.BeginTransaction(
                    IsolationLevel.Serializable))
                using (SqlCommand command = new SqlCommand(
                    query, connection, transaction))
                {
                    command.Parameters.Add("@QuestionCount", SqlDbType.Int)
                        .Value = questionCount;
                    command.Parameters.Add("@RequiredCorrectAnswers", SqlDbType.Int)
                        .Value = requiredCorrectAnswers;
                    command.Parameters.Add("@SourceDocumentID", SqlDbType.Int)
                        .Value = sourceDocumentID.HasValue
                            ? (object)sourceDocumentID.Value
                            : DBNull.Value;
                    command.Parameters.Add("@UpdatedByUserID", SqlDbType.Int)
                        .Value = updatedByUserID;
                    command.Parameters.Add("@DurationSeconds", SqlDbType.Int)
                        .Value = durationSeconds;

                    bool saved = command.ExecuteNonQuery() > 0;
                    transaction.Commit();
                    return saved;
                }
            }
        }
    }
}
