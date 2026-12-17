using System;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static DVLD_DataAccess.clsCountryData;
using System.Net;
using System.Security.Policy;
using System.ComponentModel;

namespace DVLD_DataAccess
{
    public class clsLicenseData
    {
        // One connection/transaction keeps the application, successor and old license consistent.
        public static int IssueSuccessorLicense(
            int oldLicenseID, int driverID, int licenseClass, int applicationTypeID,
            float applicationFees, DateTime issueDate, DateTime expirationDate,
            string notes, float licenseFees, byte issueReason, int createdByUserID,
            out int applicationID)
        {
            applicationID = -1;
            using (SqlConnection connection = new SqlConnection(clsDataAccessSettings.ConnectionString))
            {
                connection.Open();
                using (SqlTransaction transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    int personID;
                    using (SqlCommand current = new SqlCommand(@"
                        SELECT D.PersonID
                        FROM Licenses L WITH (UPDLOCK, HOLDLOCK)
                        INNER JOIN Drivers D ON D.DriverID = L.DriverID
                        WHERE L.LicenseID = @OldLicenseID AND L.IsActive = 1
                          AND L.DriverID = @DriverID AND L.LicenseClass = @LicenseClass;",
                        connection, transaction))
                    {
                        current.Parameters.AddWithValue("@OldLicenseID", oldLicenseID);
                        current.Parameters.AddWithValue("@DriverID", driverID);
                        current.Parameters.AddWithValue("@LicenseClass", licenseClass);
                        object result = current.ExecuteScalar();
                        if (result == null || result == DBNull.Value)
                            return -1; // Disposing rolls back; another request may have replaced it.
                        personID = Convert.ToInt32(result);
                    }

                    int newApplicationID;
                    using (SqlCommand application = new SqlCommand(@"
                        INSERT INTO Applications
                            (ApplicantPersonID, ApplicationDate, ApplicationTypeID,
                             ApplicationStatus, LastStatusDate, PaidFees, CreatedByUserID)
                        VALUES (@PersonID, @IssueDate, @ApplicationTypeID, 3,
                                @IssueDate, @PaidFees, @CreatedByUserID);
                        SELECT SCOPE_IDENTITY();", connection, transaction))
                    {
                        application.Parameters.AddWithValue("@PersonID", personID);
                        application.Parameters.AddWithValue("@IssueDate", issueDate);
                        application.Parameters.AddWithValue("@ApplicationTypeID", applicationTypeID);
                        application.Parameters.AddWithValue("@PaidFees", applicationFees);
                        application.Parameters.AddWithValue("@CreatedByUserID", createdByUserID);
                        newApplicationID = Convert.ToInt32(application.ExecuteScalar());
                    }

                    int newLicenseID;
                    using (SqlCommand license = new SqlCommand(@"
                        INSERT INTO Licenses
                            (ApplicationID, DriverID, LicenseClass, IssueDate, ExpirationDate,
                             Notes, PaidFees, IsActive, IssueReason, CreatedByUserID)
                        VALUES (@ApplicationID, @DriverID, @LicenseClass, @IssueDate,
                                @ExpirationDate, @Notes, @PaidFees, 1, @IssueReason, @CreatedByUserID);
                        SELECT SCOPE_IDENTITY();", connection, transaction))
                    {
                        license.Parameters.AddWithValue("@ApplicationID", newApplicationID);
                        license.Parameters.AddWithValue("@DriverID", driverID);
                        license.Parameters.AddWithValue("@LicenseClass", licenseClass);
                        license.Parameters.AddWithValue("@IssueDate", issueDate);
                        license.Parameters.AddWithValue("@ExpirationDate", expirationDate);
                        license.Parameters.AddWithValue("@Notes", string.IsNullOrEmpty(notes) ? (object)DBNull.Value : notes);
                        license.Parameters.AddWithValue("@PaidFees", licenseFees);
                        license.Parameters.AddWithValue("@IssueReason", issueReason);
                        license.Parameters.AddWithValue("@CreatedByUserID", createdByUserID);
                        newLicenseID = Convert.ToInt32(license.ExecuteScalar());
                    }

                    using (SqlCommand deactivate = new SqlCommand(@"
                        UPDATE Licenses SET IsActive = 0
                        WHERE LicenseID = @OldLicenseID AND IsActive = 1;", connection, transaction))
                    {
                        deactivate.Parameters.AddWithValue("@OldLicenseID", oldLicenseID);
                        if (deactivate.ExecuteNonQuery() != 1)
                            throw new InvalidOperationException("The original license could not be deactivated.");
                    }

                    transaction.Commit();
                    applicationID = newApplicationID;
                    return newLicenseID;
                }
            }
        }

        public static bool GetLicenseInfoByID(
            int LicenseID,
            ref int ApplicationID,
            ref int DriverID,
            ref int LicenseClass,
            ref DateTime IssueDate,
            ref DateTime ExpirationDate,
            ref string Notes,
            ref float PaidFees,
            ref bool IsActive,
            ref byte IssueReason,
            ref int CreatedByUserID)
        {
            bool isFound = false;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query =
                "SELECT * FROM Licenses WHERE LicenseID = @LicenseID";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue("@LicenseID", LicenseID);

            try
            {
                connection.Open();

                SqlDataReader reader = command.ExecuteReader();

                if (reader.Read())
                {
                    isFound = true;

                    ApplicationID = (int)reader["ApplicationID"];
                    DriverID = (int)reader["DriverID"];
                    LicenseClass = (int)reader["LicenseClass"];
                    IssueDate = (DateTime)reader["IssueDate"];
                    ExpirationDate = (DateTime)reader["ExpirationDate"];

                    if (reader["Notes"] == DBNull.Value)
                        Notes = "";
                    else
                        Notes = (string)reader["Notes"];

                    PaidFees = Convert.ToSingle(reader["PaidFees"]);
                    IsActive = (bool)reader["IsActive"];
                    IssueReason = (byte)reader["IssueReason"];

                    CreatedByUserID =
                        (int)reader["CreatedByUserID"];
                }
                else
                {
                    isFound = false;
                }

                reader.Close();
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return isFound;
        }


        public static DataTable GetAllLicenses()
        {
            DataTable dt = new DataTable();

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = "SELECT * FROM Licenses";

            SqlCommand command =
                new SqlCommand(query, connection);

            try
            {
                connection.Open();

                SqlDataReader reader = command.ExecuteReader();

                if (reader.HasRows)
                {
                    dt.Load(reader);
                }

                reader.Close();
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return dt;
        }


        public static DataTable GetDriverLicenses(int DriverID)
        {
            DataTable dt = new DataTable();

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = @"SELECT     
                            Licenses.LicenseID,
                            ApplicationID,
                            LicenseClasses.ClassName,
                            Licenses.IssueDate, 
                            Licenses.ExpirationDate,
                            Licenses.IsActive
                            FROM Licenses
                            INNER JOIN LicenseClasses
                            ON Licenses.LicenseClass = LicenseClasses.LicenseClassID
                            WHERE DriverID = @DriverID
                            ORDER BY IsActive DESC, ExpirationDate DESC";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@DriverID", DriverID);

            try
            {
                connection.Open();

                SqlDataReader reader =
                    command.ExecuteReader();

                if (reader.HasRows)
                {
                    dt.Load(reader);
                }

                reader.Close();
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return dt;
        }


        public static int AddNewLicense(
            int ApplicationID,
            int DriverID,
            int LicenseClass,
            DateTime IssueDate,
            DateTime ExpirationDate,
            string Notes,
            float PaidFees,
            bool IsActive,
            byte IssueReason,
            int CreatedByUserID)
        {
            int LicenseID = -1;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = @"
                INSERT INTO Licenses
                (
                    ApplicationID,
                    DriverID,
                    LicenseClass,
                    IssueDate,
                    ExpirationDate,
                    Notes,
                    PaidFees,
                    IsActive,
                    IssueReason,
                    CreatedByUserID
                )
                VALUES
                (
                    @ApplicationID,
                    @DriverID,
                    @LicenseClass,
                    @IssueDate,
                    @ExpirationDate,
                    @Notes,
                    @PaidFees,
                    @IsActive,
                    @IssueReason,
                    @CreatedByUserID
                );

                SELECT SCOPE_IDENTITY();";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@ApplicationID", ApplicationID);

            command.Parameters.AddWithValue(
                "@DriverID", DriverID);

            command.Parameters.AddWithValue(
                "@LicenseClass", LicenseClass);

            command.Parameters.AddWithValue(
                "@IssueDate", IssueDate);

            command.Parameters.AddWithValue(
                "@ExpirationDate", ExpirationDate);

            if (Notes == "")
                command.Parameters.AddWithValue(
                    "@Notes", DBNull.Value);
            else
                command.Parameters.AddWithValue(
                    "@Notes", Notes);

            command.Parameters.AddWithValue(
                "@PaidFees", PaidFees);

            command.Parameters.AddWithValue(
                "@IsActive", IsActive);

            command.Parameters.AddWithValue(
                "@IssueReason", IssueReason);

            command.Parameters.AddWithValue(
                "@CreatedByUserID", CreatedByUserID);

            try
            {
                connection.Open();

                object result =
                    command.ExecuteScalar();

                if (result != null &&
                    int.TryParse(
                        result.ToString(),
                        out int insertedID))
                {
                    LicenseID = insertedID;
                }
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return LicenseID;
        }


        public static bool UpdateLicense(
            int LicenseID,
            int ApplicationID,
            int DriverID,
            int LicenseClass,
            DateTime IssueDate,
            DateTime ExpirationDate,
            string Notes,
            float PaidFees,
            bool IsActive,
            byte IssueReason,
            int CreatedByUserID)
        {
            int rowsAffected = 0;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = @"UPDATE Licenses
                             SET
                                ApplicationID = @ApplicationID,
                                DriverID = @DriverID,
                                LicenseClass = @LicenseClass,
                                IssueDate = @IssueDate,
                                ExpirationDate = @ExpirationDate,
                                Notes = @Notes,
                                PaidFees = @PaidFees,
                                IsActive = @IsActive,
                                IssueReason = @IssueReason,
                                CreatedByUserID = @CreatedByUserID
                             WHERE LicenseID = @LicenseID";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@LicenseID", LicenseID);

            command.Parameters.AddWithValue(
                "@ApplicationID", ApplicationID);

            command.Parameters.AddWithValue(
                "@DriverID", DriverID);

            command.Parameters.AddWithValue(
                "@LicenseClass", LicenseClass);

            command.Parameters.AddWithValue(
                "@IssueDate", IssueDate);

            command.Parameters.AddWithValue(
                "@ExpirationDate", ExpirationDate);

            if (Notes == "")
                command.Parameters.AddWithValue(
                    "@Notes", DBNull.Value);
            else
                command.Parameters.AddWithValue(
                    "@Notes", Notes);

            command.Parameters.AddWithValue(
                "@PaidFees", PaidFees);

            command.Parameters.AddWithValue(
                "@IsActive", IsActive);

            command.Parameters.AddWithValue(
                "@IssueReason", IssueReason);

            command.Parameters.AddWithValue(
                "@CreatedByUserID", CreatedByUserID);

            try
            {
                connection.Open();

                rowsAffected =
                    command.ExecuteNonQuery();
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return (rowsAffected > 0);
        }


        public static int GetActiveLicenseIDByPersonID(
            int PersonID,
            int LicenseClassID)
        {
            int LicenseID = -1;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = @"SELECT Licenses.LicenseID
                             FROM Licenses
                             INNER JOIN Drivers
                             ON Licenses.DriverID = Drivers.DriverID
                             WHERE
                                Licenses.LicenseClass = @LicenseClass
                                AND Drivers.PersonID = @PersonID
                                AND IsActive = 1;";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@PersonID", PersonID);

            command.Parameters.AddWithValue(
                "@LicenseClass", LicenseClassID);

            try
            {
                connection.Open();

                object result =
                    command.ExecuteScalar();

                if (result != null &&
                    int.TryParse(
                        result.ToString(),
                        out int insertedID))
                {
                    LicenseID = insertedID;
                }
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return LicenseID;
        }


        public static bool DeactivateLicense(int LicenseID)
        {
            int rowsAffected = 0;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query = @"UPDATE Licenses
                             SET IsActive = 0
                             WHERE LicenseID = @LicenseID";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@LicenseID", LicenseID);

            try
            {
                connection.Open();

                rowsAffected =
                    command.ExecuteNonQuery();
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return (rowsAffected > 0);
        }
        public static int GetLicenseIDByApplicationID(int ApplicationID)
        {
            int LicenseID = -1;

            SqlConnection connection =
                new SqlConnection(clsDataAccessSettings.ConnectionString);

            string query =
                @"SELECT LicenseID
          FROM Licenses
          WHERE ApplicationID = @ApplicationID";

            SqlCommand command =
                new SqlCommand(query, connection);

            command.Parameters.AddWithValue(
                "@ApplicationID", ApplicationID);

            try
            {
                connection.Open();

                object result = command.ExecuteScalar();

                if (result != null &&
                    int.TryParse(result.ToString(), out int returnedLicenseID))
                {
                    LicenseID = returnedLicenseID;
                }
            }
            catch (Exception)
            {
                throw;
            }
            finally
            {
                connection.Close();
            }

            return LicenseID;
        }
    }
}
