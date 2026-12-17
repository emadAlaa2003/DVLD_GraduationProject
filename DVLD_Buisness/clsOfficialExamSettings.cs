using System;
using DVLD_DataAccess;

namespace DVLD_Buisness
{
    public sealed class clsOfficialExamSettings
    {
        public int QuestionCount { get; set; }

        public int RequiredCorrectAnswers { get; set; }

        public int DurationSeconds { get; set; }

        // Null selects from the entire eligible question bank.
        public int? SourceDocumentID { get; set; }

        public clsOfficialExamSettings()
        {
            QuestionCount = 5;
            RequiredCorrectAnswers = 4;
            DurationSeconds = 900;
            SourceDocumentID = null;
        }

        public static clsOfficialExamSettings Find()
        {
            int questionCount;
            int requiredCorrectAnswers;
            int? sourceDocumentID;
            int durationSeconds;

            if (!clsOfficialExamSettingsData.GetSettings(
                out questionCount,
                out requiredCorrectAnswers,
                out sourceDocumentID,
                out durationSeconds))
            {
                return null;
            }

            return new clsOfficialExamSettings
            {
                QuestionCount = questionCount,
                RequiredCorrectAnswers = requiredCorrectAnswers,
                SourceDocumentID = sourceDocumentID,
                DurationSeconds = durationSeconds
            };
        }

        public static int GetAvailableQuestionCount(int? sourceDocumentID)
        {
            if (sourceDocumentID.HasValue && sourceDocumentID.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(sourceDocumentID));

            return clsOfficialExamSettingsData.GetAvailableQuestionCount(
                sourceDocumentID);
        }

        public bool Save(int updatedByUserID)
        {
            if (QuestionCount < 1 || QuestionCount > 200)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(QuestionCount),
                    "Question count must be between 1 and 200.");
            }

            if (RequiredCorrectAnswers < 1 ||
                RequiredCorrectAnswers > QuestionCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(RequiredCorrectAnswers),
                    "Required correct answers must be between 1 and the question count.");
            }

            if (updatedByUserID <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(updatedByUserID),
                    "A valid employee is required to save exam settings.");
            }

            if (DurationSeconds < 60 || DurationSeconds > 86400)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(DurationSeconds),
                    "Exam duration must be between 1 and 1440 minutes.");
            }

            if (SourceDocumentID.HasValue)
            {
                if (SourceDocumentID.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(SourceDocumentID));

                clsKnowledgeDocument document =
                    clsKnowledgeDocument.Find(SourceDocumentID.Value);

                if (document == null ||
                    !document.IsActive ||
                    document.ProcessingStatus != "Ready")
                {
                    throw new InvalidOperationException(
                        "The source document must be active and ready.");
                }
            }

            int availableQuestionCount = GetAvailableQuestionCount(
                SourceDocumentID);

            if (availableQuestionCount < QuestionCount)
            {
                throw new InvalidOperationException(
                    "Not enough valid, approved and active questions are available. " +
                    "Available questions: " + availableQuestionCount + ".");
            }

            return clsOfficialExamSettingsData.SaveSettings(
                QuestionCount,
                RequiredCorrectAnswers,
                SourceDocumentID,
                updatedByUserID,
                DurationSeconds);
        }
    }
}
