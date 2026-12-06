using System;
using System.Data;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;

namespace DVLD_DataAccess
{
    public static class clsQuestionBankData
    {
        public sealed class NewQuestion
        {
            public string QuestionText { get; set; }
            public string QuestionType { get; set; }
            public string OptionA { get; set; }
            public string OptionB { get; set; }
            public string OptionC { get; set; }
            public string OptionD { get; set; }
            public string CorrectOption { get; set; }
            public string Explanation { get; set; }
            public int? SourceDocumentID { get; set; }
            public int? SourcePageNumber { get; set; }
            public string SourceEvidence { get; set; }
            public int? SourceChunkIndex { get; set; }
            public string ReviewStatus { get; set; } = "Draft";
        }

        public static int AddNewQuestion(
            string questionText, string questionType, string optionA, string optionB,
            string optionC, string optionD, string correctOption, string explanation,
            int? sourceDocumentID, int? sourcePageNumber, string sourceEvidence = null,
            int? sourceChunkIndex = null, string reviewStatus = "Draft")
        {
            NewQuestion question = new NewQuestion
            {
                QuestionText = questionText, QuestionType = questionType,
                OptionA = optionA, OptionB = optionB, OptionC = optionC, OptionD = optionD,
                CorrectOption = correctOption, Explanation = explanation,
                SourceDocumentID = sourceDocumentID, SourcePageNumber = sourcePageNumber,
                SourceEvidence = sourceEvidence, SourceChunkIndex = sourceChunkIndex,
                ReviewStatus = reviewStatus
            };
            using (SqlConnection connection = new SqlConnection(clsDataAccessSettings.ConnectionString))
            {
                connection.Open();
                return InsertQuestion(connection, null, question);
            }
        }

        public static int[] AddNewQuestions(IReadOnlyList<NewQuestion> questions, int? questionGenerationJobID = null)
        {
            if (questions == null) throw new ArgumentNullException(nameof(questions));
            if (questions.Count == 0) return new int[0];
            using (SqlConnection connection = new SqlConnection(clsDataAccessSettings.ConnectionString))
            {
                connection.Open();
                using (SqlTransaction transaction = connection.BeginTransaction())
                {
                    int[] ids = new int[questions.Count];
                    for (int i = 0; i < questions.Count; i++)
                    {
                        if (questions[i] == null) throw new ArgumentException("A question is missing.", nameof(questions));
                        ids[i] = InsertQuestion(connection, transaction, questions[i]);
                        if (ids[i] <= 0) throw new InvalidOperationException("Question could not be saved.");
                    }
                    if (questionGenerationJobID.HasValue)
                    {
                        using (SqlCommand complete = new SqlCommand(@"
                            UPDATE QuestionGenerationJobs
                            SET Status = 'Completed', FinishedAt = SYSDATETIME(),
                                GeneratedQuestionsCount = @Count, ErrorMessage = NULL
                            WHERE QuestionGenerationJobID = @JobID AND Status = 'Processing';",
                            connection, transaction))
                        {
                            complete.Parameters.Add("@Count", SqlDbType.Int).Value = ids.Length;
                            complete.Parameters.Add("@JobID", SqlDbType.Int).Value = questionGenerationJobID.Value;
                            if (complete.ExecuteNonQuery() != 1)
                                throw new InvalidOperationException("Question generation job could not be completed.");
                        }
                    }
                    transaction.Commit();
                    return ids;
                }
            }
        }

        private static int InsertQuestion(SqlConnection connection, SqlTransaction transaction, NewQuestion question)
        {
            const string query = @"
                INSERT INTO QuestionBank
                    (QuestionText, QuestionType, OptionA, OptionB, OptionC, OptionD,
                     CorrectOption, Explanation, SourceDocumentID, SourcePageNumber,
                     SourceEvidence, SourceChunkIndex, ReviewStatus)
                VALUES
                    (@QuestionText, @QuestionType, @OptionA, @OptionB, @OptionC, @OptionD,
                     @CorrectOption, @Explanation, @SourceDocumentID, @SourcePageNumber,
                     @SourceEvidence, @SourceChunkIndex, @ReviewStatus);
                SELECT SCOPE_IDENTITY();";
            using (SqlCommand command = new SqlCommand(query, connection, transaction))
            {
                command.Parameters.Add("@QuestionText", SqlDbType.NVarChar, 1000).Value = question.QuestionText;
                command.Parameters.Add("@QuestionType", SqlDbType.NVarChar, 20).Value = question.QuestionType;
                command.Parameters.Add("@OptionA", SqlDbType.NVarChar, 500).Value = question.OptionA;
                command.Parameters.Add("@OptionB", SqlDbType.NVarChar, 500).Value = question.OptionB;
                command.Parameters.Add("@OptionC", SqlDbType.NVarChar, 500).Value = OptionalText(question.OptionC);
                command.Parameters.Add("@OptionD", SqlDbType.NVarChar, 500).Value = OptionalText(question.OptionD);
                command.Parameters.Add("@CorrectOption", SqlDbType.Char, 1).Value = question.CorrectOption;
                command.Parameters.Add("@Explanation", SqlDbType.NVarChar, 2000).Value = OptionalText(question.Explanation);
                command.Parameters.Add("@SourceDocumentID", SqlDbType.Int).Value = (object)question.SourceDocumentID ?? DBNull.Value;
                command.Parameters.Add("@SourcePageNumber", SqlDbType.Int).Value = (object)question.SourcePageNumber ?? DBNull.Value;
                command.Parameters.Add("@SourceEvidence", SqlDbType.NVarChar, 4000).Value = OptionalText(question.SourceEvidence);
                command.Parameters.Add("@SourceChunkIndex", SqlDbType.Int).Value = (object)question.SourceChunkIndex ?? DBNull.Value;
                command.Parameters.Add("@ReviewStatus", SqlDbType.NVarChar, 20).Value =
                    string.IsNullOrWhiteSpace(question.ReviewStatus) ? "Draft" : question.ReviewStatus;
                return Convert.ToInt32(command.ExecuteScalar());
            }
        }

        private static object OptionalText(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? (object)DBNull.Value : value;
        }


        // =====================================================
        // فحص التكرار قبل حفظ السؤال
        // =====================================================
        // يعتبر السؤال مكرراً إذا كان في نفس الوثيقة:
        // 1) نفس نص السؤال تماماً بعد Trim
        // أو
        // 2) نفس SourceEvidence تماماً بعد Trim
        //
        // الأسئلة المرفوضة أو غير الفعالة لا تمنع إنشاء سؤال جديد.
        // =====================================================

        public static bool IsDuplicateQuestion(
            string questionText,
            int? sourceDocumentID,
            string sourceEvidence)
        {
            if (string.IsNullOrWhiteSpace(
                    questionText))
            {
                return false;
            }


            using (SqlConnection connection =
                   new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    SELECT CASE
                        WHEN EXISTS
                        (
                            SELECT 1
                            FROM QuestionBank
                            WHERE
                                ISNULL(IsActive, 1) = 1

                                AND ISNULL(
                                        ReviewStatus,
                                        N'Draft'
                                    ) <> N'Rejected'

                                AND
                                (
                                    (
                                        SourceDocumentID =
                                            @SourceDocumentID
                                    )
                                    OR
                                    (
                                        SourceDocumentID IS NULL
                                        AND
                                        @SourceDocumentID IS NULL
                                    )
                                )

                                AND
                                (
                                    LTRIM(RTRIM(QuestionText)) =
                                        LTRIM(RTRIM(@QuestionText))

                                    OR
                                    (
                                        @SourceEvidence IS NOT NULL
                                        AND
                                        SourceEvidence IS NOT NULL
                                        AND
                                        LTRIM(RTRIM(SourceEvidence)) =
                                            LTRIM(RTRIM(@SourceEvidence))
                                    )
                                )
                        )
                        THEN 1
                        ELSE 0
                    END;";


                using (SqlCommand command =
                       new SqlCommand(
                           query,
                           connection))
                {
                    command.Parameters.Add(
                        "@QuestionText",
                        SqlDbType.NVarChar,
                        1000).Value =
                        questionText.Trim();


                    command.Parameters.Add(
                        "@SourceDocumentID",
                        SqlDbType.Int).Value =
                        sourceDocumentID.HasValue
                            ? (object)sourceDocumentID.Value
                            : DBNull.Value;


                    command.Parameters.Add(
                        "@SourceEvidence",
                        SqlDbType.NVarChar,
                        4000).Value =
                        string.IsNullOrWhiteSpace(
                            sourceEvidence)
                            ? (object)DBNull.Value
                            : sourceEvidence.Trim();


                    connection.Open();


                    object result =
                        command.ExecuteScalar();


                    return
                        result != null &&
                        result != DBNull.Value &&
                        Convert.ToInt32(result) == 1;
                }
            }
        }

        // =====================================================
        // تحديث حالة مراجعة السؤال
        // Draft -> Approved / Rejected
        // =====================================================

        public static bool UpdateReviewStatus(
            int questionID,
            string reviewStatus)
        {
            if (questionID <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(questionID));
            }


            if (reviewStatus != "Approved" &&
                reviewStatus != "Rejected")
            {
                throw new ArgumentException(
                    "ReviewStatus must be Approved or Rejected.",
                    nameof(reviewStatus));
            }


            using (SqlConnection connection =
                   new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    UPDATE QuestionBank
                    SET ReviewStatus = @ReviewStatus
                    WHERE QuestionID = @QuestionID;";


                using (SqlCommand command =
                       new SqlCommand(
                           query,
                           connection))
                {
                    command.Parameters.Add(
                        "@QuestionID",
                        SqlDbType.Int).Value =
                        questionID;


                    command.Parameters.Add(
                        "@ReviewStatus",
                        SqlDbType.NVarChar,
                        20).Value =
                        reviewStatus;


                    connection.Open();


                    int affectedRows =
                        command.ExecuteNonQuery();


                    return affectedRows > 0;
                }
            }
        }

        // =====================================================
        // جلب سؤال واحد حسب QuestionID
        // يستخدمه Business Layer في Find(...)
        // =====================================================

        public static bool GetQuestionInfoByID(
            int questionID,
            ref string questionText,
            ref string questionType,
            ref string optionA,
            ref string optionB,
            ref string optionC,
            ref string optionD,
            ref string correctOption,
            ref string explanation,
            ref int? sourceDocumentID,
            ref int? sourcePageNumber,
            ref string sourceEvidence,
            ref int? sourceChunkIndex,
            ref string reviewStatus,
            ref DateTime createdAt,
            ref bool isActive)
        {
            if (questionID <= 0)
            {
                return false;
            }


            using (SqlConnection connection =
                   new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    SELECT TOP 1
                        QuestionText,
                        QuestionType,
                        OptionA,
                        OptionB,
                        OptionC,
                        OptionD,
                        CorrectOption,
                        Explanation,
                        SourceDocumentID,
                        SourcePageNumber,
                        SourceEvidence,
                        SourceChunkIndex,
                        ReviewStatus,
                        CreatedAt,
                        IsActive
                    FROM QuestionBank
                    WHERE QuestionID = @QuestionID;";


                using (SqlCommand command =
                       new SqlCommand(
                           query,
                           connection))
                {
                    command.Parameters.Add(
                        "@QuestionID",
                        SqlDbType.Int).Value =
                        questionID;


                    connection.Open();


                    using (SqlDataReader reader =
                           command.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            return false;
                        }


                        questionText =
                            reader["QuestionText"] == DBNull.Value
                                ? string.Empty
                                : reader["QuestionText"].ToString();

                        questionType =
                            reader["QuestionType"] == DBNull.Value
                                ? "MultipleChoice"
                                : reader["QuestionType"].ToString();

                        optionA =
                            reader["OptionA"] == DBNull.Value
                                ? string.Empty
                                : reader["OptionA"].ToString();

                        optionB =
                            reader["OptionB"] == DBNull.Value
                                ? string.Empty
                                : reader["OptionB"].ToString();

                        optionC =
                            reader["OptionC"] == DBNull.Value
                                ? string.Empty
                                : reader["OptionC"].ToString();

                        optionD =
                            reader["OptionD"] == DBNull.Value
                                ? string.Empty
                                : reader["OptionD"].ToString();

                        correctOption =
                            reader["CorrectOption"] == DBNull.Value
                                ? string.Empty
                                : reader["CorrectOption"].ToString();

                        explanation =
                            reader["Explanation"] == DBNull.Value
                                ? string.Empty
                                : reader["Explanation"].ToString();

                        sourceDocumentID =
                            reader["SourceDocumentID"] == DBNull.Value
                                ? (int?)null
                                : Convert.ToInt32(
                                    reader["SourceDocumentID"]);

                        sourcePageNumber =
                            reader["SourcePageNumber"] == DBNull.Value
                                ? (int?)null
                                : Convert.ToInt32(
                                    reader["SourcePageNumber"]);

                        sourceEvidence =
                            reader["SourceEvidence"] == DBNull.Value
                                ? string.Empty
                                : reader["SourceEvidence"].ToString();

                        sourceChunkIndex =
                            reader["SourceChunkIndex"] == DBNull.Value
                                ? (int?)null
                                : Convert.ToInt32(
                                    reader["SourceChunkIndex"]);

                        reviewStatus =
                            reader["ReviewStatus"] == DBNull.Value
                                ? "Draft"
                                : reader["ReviewStatus"].ToString();

                        createdAt =
                            reader["CreatedAt"] == DBNull.Value
                                ? DateTime.MinValue
                                : Convert.ToDateTime(
                                    reader["CreatedAt"]);

                        isActive =
                            reader["IsActive"] == DBNull.Value
                                ? true
                                : Convert.ToBoolean(
                                    reader["IsActive"]);


                        return true;
                    }
                }
            }
        }


        // =====================================================
        // تعديل محتوى السؤال
        // أي تعديل يعيد السؤال إلى Draft لإعادة مراجعته
        // بيانات المصدر لا يتم تعديلها هنا للحفاظ على provenance
        // =====================================================

        public static bool UpdateQuestion(
            int questionID,
            string questionText,
            string questionType,
            string optionA,
            string optionB,
            string optionC,
            string optionD,
            string correctOption,
            string explanation)
        {
            if (questionID <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(questionID));
            }


            using (SqlConnection connection =
                   new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    UPDATE QuestionBank
                    SET
                        QuestionText = @QuestionText,
                        QuestionType = @QuestionType,
                        OptionA = @OptionA,
                        OptionB = @OptionB,
                        OptionC = @OptionC,
                        OptionD = @OptionD,
                        CorrectOption = @CorrectOption,
                        Explanation = @Explanation,
                        ReviewStatus = N'Draft'
                    WHERE QuestionID = @QuestionID;";


                using (SqlCommand command =
                       new SqlCommand(
                           query,
                           connection))
                {
                    command.Parameters.Add(
                        "@QuestionID",
                        SqlDbType.Int).Value =
                        questionID;

                    command.Parameters.Add(
                        "@QuestionText",
                        SqlDbType.NVarChar,
                        1000).Value =
                        questionText;

                    command.Parameters.Add(
                        "@QuestionType",
                        SqlDbType.NVarChar,
                        20).Value =
                        questionType;

                    command.Parameters.Add(
                        "@OptionA",
                        SqlDbType.NVarChar,
                        500).Value =
                        optionA;

                    command.Parameters.Add(
                        "@OptionB",
                        SqlDbType.NVarChar,
                        500).Value =
                        optionB;

                    command.Parameters.Add(
                        "@OptionC",
                        SqlDbType.NVarChar,
                        500).Value =
                        string.IsNullOrWhiteSpace(optionC)
                            ? (object)DBNull.Value
                            : optionC;

                    command.Parameters.Add(
                        "@OptionD",
                        SqlDbType.NVarChar,
                        500).Value =
                        string.IsNullOrWhiteSpace(optionD)
                            ? (object)DBNull.Value
                            : optionD;

                    command.Parameters.Add(
                        "@CorrectOption",
                        SqlDbType.Char,
                        1).Value =
                        correctOption;

                    command.Parameters.Add(
                        "@Explanation",
                        SqlDbType.NVarChar,
                        2000).Value =
                        string.IsNullOrWhiteSpace(explanation)
                            ? (object)DBNull.Value
                            : explanation;


                    connection.Open();


                    int affectedRows =
                        command.ExecuteNonQuery();


                    return affectedRows > 0;
                }
            }
        }



        // =====================================================
        // جلب جميع أسئلة بنك الأسئلة لشاشة الإدارة
        // =====================================================

        public static DataTable GetRandomApprovedQuestions(int questionCount)
        {
            if (questionCount < 1 || questionCount > 20)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(questionCount),
                    "Question count must be between 1 and 20.");
            }

            DataTable table = new DataTable();

            using (SqlConnection connection = new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    SELECT TOP (@QuestionCount)
                        QuestionID,
                        QuestionText,
                        QuestionType,
                        OptionA,
                        OptionB,
                        OptionC,
                        OptionD,
                        CorrectOption,
                        Explanation
                    FROM dbo.QuestionBank
                    WHERE ReviewStatus = N'Approved'
                      AND IsActive = 1
                      AND NULLIF(LTRIM(RTRIM(QuestionText)), N'') IS NOT NULL
                      AND NULLIF(LTRIM(RTRIM(OptionA)), N'') IS NOT NULL
                      AND NULLIF(LTRIM(RTRIM(OptionB)), N'') IS NOT NULL
                      AND
                      (
                          (QuestionType = N'MultipleChoice'
                           AND NULLIF(LTRIM(RTRIM(OptionC)), N'') IS NOT NULL
                           AND NULLIF(LTRIM(RTRIM(OptionD)), N'') IS NOT NULL
                           AND CorrectOption IN ('A', 'B', 'C', 'D'))
                          OR
                          (QuestionType = N'TrueFalse'
                           AND CorrectOption IN ('A', 'B'))
                      )
                    ORDER BY NEWID();";

                using (SqlCommand command = new SqlCommand(query, connection))
                {
                    command.Parameters.Add(
                        "@QuestionCount", SqlDbType.Int).Value = questionCount;

                    connection.Open();

                    using (SqlDataReader reader = command.ExecuteReader())
                    {
                        table.Load(reader);
                    }
                }
            }

            return table;
        }

        public static DataTable GetAllQuestions()
        {
            DataTable table =
                new DataTable();


            using (SqlConnection connection =
                   new SqlConnection(
                       clsDataAccessSettings.ConnectionString))
            {
                string query = @"
                    SELECT
                        QuestionID,
                        QuestionText,
                        QuestionType,
                        OptionA,
                        OptionB,
                        OptionC,
                        OptionD,
                        CorrectOption,
                        Explanation,
                        SourceDocumentID,
                        SourcePageNumber,
                        SourceEvidence,
                        SourceChunkIndex,
                        ReviewStatus,
                        CreatedAt,
                        IsActive
                    FROM QuestionBank
                    ORDER BY QuestionID DESC;";


                using (SqlCommand command =
                       new SqlCommand(
                           query,
                           connection))
                {
                    connection.Open();


                    using (SqlDataReader reader =
                           command.ExecuteReader())
                    {
                        table.Load(
                            reader);
                    }
                }
            }


            return table;
        }

        public static bool SetQuestionActive(int questionID, bool isActive)
        {
            if (questionID <= 0)
                return false;

            using (SqlConnection connection = new SqlConnection(
                clsDataAccessSettings.ConnectionString))
            {
                string query = @"
            UPDATE QuestionBank
            SET IsActive = @IsActive
            WHERE QuestionID = @QuestionID";

                using (SqlCommand command =
                    new SqlCommand(query, connection))
                {
                    command.Parameters.Add(
                        "@QuestionID", SqlDbType.Int).Value =
                        questionID;

                    command.Parameters.Add(
                        "@IsActive", SqlDbType.Bit).Value =
                        isActive;

                    connection.Open();

                    return command.ExecuteNonQuery() > 0;
                }
            }
        }

        public static bool DeleteQuestion(int questionID)
        {
            if (questionID <= 0)
                return false;

            using (SqlConnection connection = new SqlConnection(
                clsDataAccessSettings.ConnectionString))
            {
                string query = @"
            DELETE FROM dbo.QuestionBank
            WHERE QuestionID = @QuestionID
              AND NOT EXISTS
              (
                  SELECT 1
                  FROM dbo.OfficialExamQuestions
                  WHERE QuestionID = @QuestionID
              );";

                using (SqlCommand command =
                    new SqlCommand(query, connection))
                {
                    command.Parameters.Add(
                        "@QuestionID", SqlDbType.Int).Value =
                        questionID;

                    connection.Open();

                    return command.ExecuteNonQuery() > 0;
                }
            }
        }

    }
}
