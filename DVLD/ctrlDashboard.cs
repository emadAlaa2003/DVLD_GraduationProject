using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DVLD.Applications;
using DVLD.Classes;
using DVLD.People;
using DVLD_Buisness;

namespace DVLD
{
    public partial class ctrlDashboard : UserControl
    {
        public ctrlDashboard()
        {
            InitializeComponent();
            Disposed += (s, e) => _dashboardRead?.Cancel();
            this.Load += ctrlDashboard_Load;
            dgvTodayAppointments.CellFormatting +=
    dgvTodayAppointments_CellFormatting;
        }


        private void dgvTodayAppointments_CellFormatting(
            object sender,
            DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 ||
                e.Value == null || e.Value == DBNull.Value)
                return;

            bool isArabic =
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

            if (!isArabic)
                return;

            string columnName =
                dgvTodayAppointments.Columns[e.ColumnIndex].DataPropertyName;

            string value = Convert.ToString(e.Value);

            if (columnName == "TestType")
            {
                switch (value)
                {
                    case "Vision Test":
                        e.Value = "فحص النظر";
                        break;

                    case "Written Test":
                        e.Value = "الاختبار النظري";
                        break;

                    case "Street Test":
                        e.Value = "اختبار القيادة العملي";
                        break;
                }

                e.FormattingApplied = true;
            }
            else if (columnName == "Status")
            {
                switch (value)
                {
                    case "Scheduled":
                        e.Value = "مجدول";
                        break;

                    case "Completed":
                        e.Value = "مكتمل";
                        break;
                }

                e.FormattingApplied = true;
            }
            else if (columnName == "AppointmentTime")
            {
                if (e.Value is DateTime appointmentTime)
                {
                    string time =
                        appointmentTime.ToString("hh:mm");

                    string period =
                        appointmentTime.Hour < 12
                            ? " صباحًا"
                            : " مساءً";

                    e.Value = time + period;
                    e.FormattingApplied = true;
                }
            }
        }


        private string _Translate(string arabic, string english)
        {
            bool isArabic =
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

            return isArabic ? arabic : english;
        }



        private void ctrlDashboard_Load(object sender, EventArgs e)
        {
            bool isArabic =
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

            string username =
                clsGlobal.CurrentUser?.UserName ??
                _Translate("مستخدم", "User");

            lblWelcome.Text =
                _Translate("مرحبًا، ", "Welcome, ") + username;

            CultureInfo dateCulture =
                CultureInfo.GetCultureInfo(
                    isArabic ? "ar-PS" : "en-US");

            lblDate.Text = DateTime.Now.ToString(
                isArabic ? "dddd، d MMMM yyyy"
                         : "dddd, MMMM d, yyyy",
                dateCulture);

            lblActiveLicensesCount.Text = lblDetainedCount.Text =
                lblTodayTestsCount.Text = lblPendingCount.Text = "…";
            RefreshDashboardData();
        }


        private sealed class DashboardSnapshot
        {
            internal int Active, Detained, Today, Pending;
            internal readonly DataTable Appointments = new DataTable();

            internal DashboardSnapshot()
            {
                Appointments.Columns.Add("TestAppointmentID", typeof(int));
                Appointments.Columns.Add("Candidate", typeof(string));
                Appointments.Columns.Add("TestType", typeof(string));
                Appointments.Columns.Add("AppointmentTime", typeof(DateTime));
                Appointments.Columns.Add("Status", typeof(string));
                Appointments.PrimaryKey = new[] { Appointments.Columns["TestAppointmentID"] };
            }
        }

        // Use only the Business contracts already on the integration branch.
        // The older contract supplies applications per person; never run that scan on the UI thread.
        private static DashboardSnapshot ReadSnapshot(DateTime day, CancellationToken stop)
        {
            var result = new DashboardSnapshot();
            stop.ThrowIfCancellationRequested();
            foreach (DataRow r in clsLicense.GetAllLicenses().Rows)
                if (Convert.ToBoolean(r["IsActive"]) && Convert.ToDateTime(r["ExpirationDate"]).Date >= day)
                    result.Active++;
            stop.ThrowIfCancellationRequested();
            foreach (DataRow r in clsDetainedLicense.GetAllDetainedLicenses().Rows)
                if (!Convert.ToBoolean(r["IsReleased"]))
                    result.Detained++;

            stop.ThrowIfCancellationRequested();
            DataTable slots = clsTestAppointment.GetAllTestAppointments();
            HashSet<int> todayLocalIds = slots.Columns.Contains("LocalDrivingLicenseApplicationID")
                ? new HashSet<int>() : null;
            foreach (DataRow slot in slots.Rows)
            {
                if (slot.IsNull("AppointmentDate") || Convert.ToDateTime(slot["AppointmentDate"]).Date != day)
                    continue;
                result.Today++;
                if (todayLocalIds != null && !slot.IsNull("LocalDrivingLicenseApplicationID"))
                    todayLocalIds.Add(Convert.ToInt32(slot["LocalDrivingLicenseApplicationID"]));
                else
                    todayLocalIds = null; // The view may not expose application IDs.
            }

            stop.ThrowIfCancellationRequested();
            var pendingIds = new HashSet<int>();
            foreach (DataRow person in clsPerson.GetAllPeople().Rows)
            {
                stop.ThrowIfCancellationRequested();
                int personId = Convert.ToInt32(person["PersonID"]);
                bool checkAppointments = false;
                foreach (DataRow app in clsApplication.GetPersonApplications(personId).Rows)
                {
                    if (!app.IsNull("ApplicationStatus") && Convert.ToInt32(app["ApplicationStatus"]) == 1)
                        pendingIds.Add(Convert.ToInt32(app["ApplicationID"]));
                    if (result.Today > 0 && !app.IsNull("LocalDrivingLicenseApplicationID") &&
                        (todayLocalIds == null || todayLocalIds.Contains(Convert.ToInt32(app["LocalDrivingLicenseApplicationID"]))))
                        checkAppointments = true;
                }
                if (!checkAppointments) continue;

                string candidate = string.Join(" ", new[] { "FirstName", "SecondName", "ThirdName", "LastName" }
                    .Select(key => Convert.ToString(person[key]).Trim()).Where(name => name.Length > 0));
                stop.ThrowIfCancellationRequested();
                foreach (DataRow appt in clsTestAppointment.GetPersonTestAppointments(personId).Rows)
                {
                    if (appt.IsNull("AppointmentDate")) continue;
                    DateTime time = Convert.ToDateTime(appt["AppointmentDate"]);
                    if (time.Date != day) continue;
                    int id = Convert.ToInt32(appt["TestAppointmentID"]);
                    bool completed = !appt.IsNull("TestID");
                    DataRow existing = result.Appointments.Rows.Find(id);
                    if (existing == null)
                        result.Appointments.Rows.Add(id, candidate, appt["TestTypeTitle"], time,
                            completed ? "Completed" : "Scheduled");
                    else if (completed)
                        existing["Status"] = "Completed";
                }
            }
            result.Pending = pendingIds.Count;
            result.Appointments.DefaultView.Sort = "AppointmentTime ASC, TestAppointmentID ASC";
            return result;
        }

        private void BindTodayAppointments(DataTable appointments)
        {
            dgvTodayAppointments.AutoGenerateColumns = true;
            dgvTodayAppointments.DataSource = appointments.DefaultView;

            if (dgvTodayAppointments.Columns.Contains("TestAppointmentID"))
            {
                dgvTodayAppointments.Columns["TestAppointmentID"].Visible = false;
            }

            if (dgvTodayAppointments.Columns.Contains("Candidate"))
            {
                dgvTodayAppointments.Columns["Candidate"].HeaderText =
     _Translate("اسم المتقدم", "Candidate");
            }

            if (dgvTodayAppointments.Columns.Contains("TestType"))
            {
                dgvTodayAppointments.Columns["TestType"].HeaderText =
     _Translate("نوع الاختبار", "Test Type");
            }

            if (dgvTodayAppointments.Columns.Contains("AppointmentTime"))
            {
                dgvTodayAppointments.Columns["AppointmentTime"].HeaderText =
    _Translate("الوقت", "Time");

                dgvTodayAppointments.Columns["AppointmentTime"]
                    .DefaultCellStyle.Format = "hh:mm tt";
            }

            if (dgvTodayAppointments.Columns.Contains("Status"))
            {
                dgvTodayAppointments.Columns["Status"].HeaderText =
    _Translate("الحالة", "Status");
            }

            bool isArabic =
    CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

            dgvTodayAppointments.RightToLeft =
                isArabic ? RightToLeft.Yes : RightToLeft.No;
            dgvTodayAppointments.ClearSelection();
        }

        private void btnAddPerson_Click(object sender, EventArgs e)
        {
            using (frmAddUpdatePerson frm = new frmAddUpdatePerson())
            {
                frm.ShowDialog();
            }

            RefreshDashboardData();
        }

        private void btnSearchLicense_Click(object sender, EventArgs e)
        {
            using (frmSearchLicense frm = new frmSearchLicense())
            {
                frm.ShowDialog(this);
            }

            
        }

        private void btnNewLicenseApplication_Click(object sender, EventArgs e)
        {
            using (frmAddUpdateLocalDrivingLicesnseApplication frm =
     new frmAddUpdateLocalDrivingLicesnseApplication())
            {
                frm.ShowDialog();
            }
            RefreshDashboardData();
        }


        private bool _readAgain;
        private CancellationTokenSource _dashboardRead;

        public async void RefreshDashboardData()
        {
            if (Disposing || IsDisposed) return;
            if (_dashboardRead != null)
            {
                _readAgain = true;
                return;
            }
            using (var read = new CancellationTokenSource())
            {
                _dashboardRead = read;
                try
                {
                    do
                    {
                        // Coalesce Load/Activated and consecutive dialog-close notifications.
                        await Task.Delay(120, read.Token);
                        _readAgain = false;
                        DateTime day = DateTime.Today;
                        DashboardSnapshot data = await Task.Run(() => ReadSnapshot(day, read.Token), read.Token);
                        if (read.IsCancellationRequested || Disposing || IsDisposed) return;
                        lblActiveLicensesCount.Text = data.Active.ToString();
                        lblDetainedCount.Text = data.Detained.ToString();
                        lblTodayTestsCount.Text = data.Today.ToString();
                        lblPendingCount.Text = data.Pending.ToString();
                        BindTodayAppointments(data.Appointments);
                    } while (_readAgain);
                }
                catch (OperationCanceledException) when (read.IsCancellationRequested) { }
                catch (Exception ex)
                {
                    if (read.IsCancellationRequested || Disposing || IsDisposed) return;
                    System.Diagnostics.Trace.TraceError("Dashboard read failed: {0}", ex.GetType().Name);
                    lblActiveLicensesCount.Text = lblDetainedCount.Text =
                        lblTodayTestsCount.Text = lblPendingCount.Text = "—";
                    var error = new DataTable();
                    error.Columns.Add(_Translate("الحالة", "Status"));
                    error.Rows.Add(_Translate("تعذّر تحميل بيانات اللوحة.", "Dashboard data could not be loaded."));
                    dgvTodayAppointments.DataSource = error;
                }
                finally { _dashboardRead = null; }
            }
        }

        private void lblPendingCount_Click(object sender, EventArgs e)
        {

        }

        private void lblTodayTestsTitle_Click(object sender, EventArgs e)
        {

        }
    }
}
