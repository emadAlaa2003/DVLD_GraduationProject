using DVLD.Classes;
using DVLD_Buisness;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DVLD.Tests
{
    public sealed class frmOfficialExamSettings : Form
    {
        private readonly bool _isArabic = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        private readonly ComboBox _documents = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly NumericUpDown _questionCount = new NumericUpDown { Minimum = 1, Maximum = 200, Value = 5, Width = 140 };
        private readonly NumericUpDown _requiredCorrect = new NumericUpDown { Minimum = 1, Maximum = 5, Value = 4, Width = 140 };
        private readonly NumericUpDown _durationMinutes = new NumericUpDown { Minimum = 1, Maximum = 1440, Value = 15, Width = 140 };
        private readonly Label _availableLabel = new Label { AutoSize = true, MaximumSize = new Size(350, 0) };
        private readonly Button _save = new Button { AutoSize = true, MinimumSize = new Size(100, 36) };
        private readonly Button _close = new Button { AutoSize = true, MinimumSize = new Size(100, 36) };
        private bool _loaded;
        private bool _busy;
        private bool _loadingOptions;
        private bool _countLoading;
        private int _availableCount = -1;
        private int _countRequestVersion;

        private sealed class DocumentChoice
        {
            public int? ID;
            public string Title;
            public bool IsAvailable = true;
            public override string ToString() { return Title; }
        }

        private sealed class LoadedData
        {
            public clsOfficialExamSettings Settings;
            public List<DocumentChoice> Documents;
        }

        public frmOfficialExamSettings()
        {
            Text = T("إعدادات الامتحان الرسمي", "Official exam settings");
            Font = new Font("Segoe UI", 10F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(660, 480);
            BackColor = Color.White;
            RightToLeft = _isArabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = _isArabic;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 2, RowCount = 8 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            var description = new Label { AutoSize = true, MaximumSize = new Size(600, 0),
                Text = T("إعداد موحد للامتحانات الجديدة. المحاولات التي بدأت تحتفظ بإعداداتها وأسئلتها.",
                    "Global settings for new exams. Started attempts retain their settings and questions.") };
            layout.Controls.Add(description, 0, 0);
            layout.SetColumnSpan(description, 2);
            AddRow(layout, 1, T("كتاب / مصدر الأسئلة", "Question source book"), _documents);
            AddRow(layout, 2, T("عدد أسئلة الامتحان", "Exam question count"), _questionCount);
            AddRow(layout, 3, T("الإجابات المطلوبة للنجاح", "Correct answers to pass"), _requiredCorrect);
            AddRow(layout, 4, T("مدة الامتحان بالدقائق", "Exam duration in minutes"), _durationMinutes);
            AddRow(layout, 5, T("الأسئلة المعتمدة المتاحة", "Available approved questions"), _availableLabel);
            var note = new Label { AutoSize = true, MaximumSize = new Size(600, 0), ForeColor = Color.DimGray,
                Text = T("يُسمح بالحفظ عندما يتوفر العدد المطلوب من الأسئلة المعتمدة والفعالة في المصدر المحدد.",
                    "Saving requires enough active, approved questions in the selected source.") };
            layout.Controls.Add(note, 0, 6);
            layout.SetColumnSpan(note, 2);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            _save.Text = T("حفظ", "Save");
            _close.Text = T("إغلاق", "Close");
            buttons.Controls.Add(_close);
            buttons.Controls.Add(_save);
            layout.Controls.Add(buttons, 0, 7);
            layout.SetColumnSpan(buttons, 2);
            for (int row = 0; row < 8; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);
            AcceptButton = _save;
            CancelButton = _close;
            _close.Click += (sender, args) => Close();
            _save.Click += async (sender, args) => await SaveAsync();
            _documents.SelectedIndexChanged += async (sender, args) =>
            {
                if (!_loadingOptions && _loaded) await RefreshAvailableCountAsync();
            };
            _questionCount.ValueChanged += (sender, args) =>
            {
                if (_requiredCorrect.Value > _questionCount.Value) _requiredCorrect.Value = _questionCount.Value;
                _requiredCorrect.Maximum = _questionCount.Value;
                UpdateState();
            };
            Shown += async (sender, args) => await LoadSettingsAsync();
            FormClosing += (sender, args) => { if (_busy) args.Cancel = true; };
            UpdateState();
        }

        private string T(string arabic, string english) { return _isArabic ? arabic : english; }

        private static void AddRow(TableLayoutPanel layout, int row, string title, Control value)
        {
            layout.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 10, 3, 10) }, 0, row);
            value.Margin = new Padding(3, 7, 3, 7);
            layout.Controls.Add(value, 1, row);
        }

        private async Task LoadSettingsAsync()
        {
            _busy = true;
            _availableLabel.Text = T("جارٍ التحميل...", "Loading...");
            UpdateState();
            try
            {
                LoadedData data = await Task.Run(() =>
                {
                    var choices = new List<DocumentChoice> { new DocumentChoice { ID = null, Title = T("كل المصادر المعتمدة", "All approved sources") } };
                    foreach (int id in clsKnowledgeDocument.GetActiveReadyDocumentIDs().OrderBy(id => id))
                    {
                        clsKnowledgeDocument document = clsKnowledgeDocument.Find(id);
                        if (document != null && document.IsActive && document.ProcessingStatus == "Ready")
                            choices.Add(new DocumentChoice { ID = id, Title = document.OriginalFileName + " (#" + id + ")" });
                    }
                    return new LoadedData { Settings = clsOfficialExamSettings.Find(), Documents = choices };
                });
                if (IsDisposed) return;
                clsOfficialExamSettings settings = data.Settings ?? new clsOfficialExamSettings { QuestionCount = 5, RequiredCorrectAnswers = 4 };
                if (settings.QuestionCount < 1 || settings.QuestionCount > 200 || settings.RequiredCorrectAnswers < 1 || settings.RequiredCorrectAnswers > settings.QuestionCount || settings.DurationSeconds < 60 || settings.DurationSeconds > 86400)
                    throw new InvalidOperationException("Stored official exam settings are invalid.");
                DocumentChoice selected = data.Documents.FirstOrDefault(choice => choice.ID == settings.SourceDocumentID);
                if (selected == null)
                {
                    selected = new DocumentChoice { ID = settings.SourceDocumentID, IsAvailable = false,
                        Title = T("المصدر المحفوظ غير جاهز أو غير فعال", "Saved source is unavailable") + " (#" + settings.SourceDocumentID + ")" };
                    data.Documents.Add(selected);
                }
                _loadingOptions = true;
                _documents.Items.AddRange(data.Documents.ToArray());
                _documents.SelectedItem = selected;
                _questionCount.Value = settings.QuestionCount;
                _requiredCorrect.Value = settings.RequiredCorrectAnswers;
                _durationMinutes.Value = Math.Ceiling(settings.DurationSeconds / 60m);
                _loaded = true;
            }
            catch (Exception exception)
            {
                ShowFailure(exception, T("تعذر تحميل إعدادات الامتحان. تحقق من اتصال قاعدة البيانات وتجهيز جدول الإعدادات، ثم افتح الشاشة مجددًا.",
                    "Could not load exam settings. Check the database connection and settings table, then reopen this window."));
                _availableLabel.Text = T("غير متاح", "Unavailable");
            }
            finally
            {
                _loadingOptions = false;
                _busy = false;
                if (!IsDisposed) UpdateState();
            }
            if (_loaded && !IsDisposed) await RefreshAvailableCountAsync();
        }

        private async Task RefreshAvailableCountAsync()
        {
            var selected = _documents.SelectedItem as DocumentChoice;
            int version = ++_countRequestVersion;
            _availableCount = -1;
            _countLoading = true;
            _availableLabel.Text = T("جارٍ حساب الأسئلة...", "Counting questions...");
            UpdateState();
            try
            {
                int count = selected != null && selected.IsAvailable
                    ? await Task.Run(() => clsOfficialExamSettings.GetAvailableQuestionCount(selected.ID)) : 0;
                if (IsDisposed || version != _countRequestVersion) return;
                _availableCount = count;
            }
            catch (Exception exception)
            {
                if (!IsDisposed && version == _countRequestVersion)
                    ShowFailure(exception, T("تعذر حساب الأسئلة المتاحة. أعد اختيار المصدر للمحاولة مجددًا.",
                        "Could not count available questions. Select the source again to retry."));
            }
            finally
            {
                if (!IsDisposed && version == _countRequestVersion) { _countLoading = false; UpdateState(); }
            }
        }

        private void UpdateState()
        {
            var selected = _documents.SelectedItem as DocumentChoice;
            bool validSource = selected != null && selected.IsAvailable;
            _documents.Enabled = _loaded && !_busy;
            _questionCount.Enabled = _loaded && !_busy;
            _requiredCorrect.Enabled = _loaded && !_busy;
            _durationMinutes.Enabled = _loaded && !_busy;
            _close.Enabled = !_busy;
            _save.Enabled = _loaded && !_busy && !_countLoading && validSource && _availableCount >= _questionCount.Value;
            if (_loaded && !_busy && !_countLoading)
            {
                _availableLabel.ForeColor = _save.Enabled ? Color.DarkGreen : Color.Firebrick;
                _availableLabel.Text = !validSource ? T("اختر مصدرًا جاهزًا وفعالًا.", "Choose an active, ready source.")
                    : _availableCount < 0 ? T("تعذر حساب العدد.", "Count unavailable.")
                    : _availableCount + (_availableCount < _questionCount.Value ? T(" — العدد غير كافٍ.", " — not enough questions.") : "");
            }
        }

        private async Task SaveAsync()
        {
            if (!_save.Enabled) return;
            if (clsGlobal.CurrentUser == null || clsGlobal.CurrentUser.UserID <= 0)
            {
                MessageBox.Show(this, T("تعذر تحديد المستخدم الحالي. أعد تسجيل الدخول.", "Current user is unavailable. Sign in again."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var selected = (DocumentChoice)_documents.SelectedItem;
            var settings = new clsOfficialExamSettings { QuestionCount = (int)_questionCount.Value,
                RequiredCorrectAnswers = (int)_requiredCorrect.Value, SourceDocumentID = selected.ID,
                DurationSeconds = (int)_durationMinutes.Value * 60 };
            int userID = clsGlobal.CurrentUser.UserID;
            _busy = true;
            UpdateState();
            try
            {
                bool saved = await Task.Run(() => settings.Save(userID));
                if (!saved) throw new InvalidOperationException("Official exam settings were not saved.");
                MessageBox.Show(this, T("تم حفظ إعدادات الامتحانات الجديدة.", "Settings saved for new exams."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                _busy = false;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception exception)
            {
                ShowFailure(exception, T("تعذر حفظ الإعدادات. تحقق من اتصال قاعدة البيانات ومن توفر العدد المطلوب من الأسئلة المعتمدة.",
                    "Could not save settings. Check the database connection and the number of available approved questions."));
            }
            finally
            {
                _busy = false;
                if (!IsDisposed) UpdateState();
            }
        }

        private void ShowFailure(Exception exception, string message)
        {
            Trace.TraceError("Official exam settings: {0}", exception);
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
