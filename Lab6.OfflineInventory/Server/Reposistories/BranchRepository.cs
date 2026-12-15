
using Microsoft.Data.SqlClient;
using Lab6.Server.Database;

namespace Lab6.Server.Repositories
{
    public class BranchRepository
    {
        // 1. Kiem tra ma chi nhanh da ton tai
        public bool BranchExists(string branchId)
        {
            string sql = @"
                SELECT COUNT(1)
                FROM dbo.Branches
                WHERE BranchId = @BranchId";

            using SqlConnection connection =
                DatabaseConnection.GetConnection();

            using SqlCommand command = new SqlCommand(sql, connection);

            command.Parameters.Add(
                "@BranchId",
                System.Data.SqlDbType.VarChar,
                50
            ).Value = branchId;

            connection.Open();

            int count = Convert.ToInt32(command.ExecuteScalar());

            return count > 0;
        }

        // 2. Them chi nhanh moi
        public void AddBranch(string branchId, string branchName)
        {
            string sql = @"
                INSERT INTO dbo.Branches (BranchId, BranchName)
                VALUES (@BranchId, @BranchName)";

            using SqlConnection connection =
                DatabaseConnection.GetConnection();

            using SqlCommand command = new SqlCommand(sql, connection);

            command.Parameters.Add(
                "@BranchId",
                System.Data.SqlDbType.VarChar,
                50
            ).Value = branchId;

            command.Parameters.Add(
                "@BranchName",
                System.Data.SqlDbType.NVarChar,
                100
            ).Value = branchName;

            connection.Open();

            command.ExecuteNonQuery();
        }

        // 3. Lay thong tin chi nhanh theo ma
        public (string BranchId, string BranchName)? GetBranchById(
            string branchId)
        {
            string sql = @"
                SELECT BranchId, BranchName
                FROM dbo.Branches
                WHERE BranchId = @BranchId";

            using SqlConnection connection =
                DatabaseConnection.GetConnection();

            using SqlCommand command = new SqlCommand(sql, connection);

            command.Parameters.Add(
                "@BranchId",
                System.Data.SqlDbType.VarChar,
                50
            ).Value = branchId;

            connection.Open();

            using SqlDataReader reader = command.ExecuteReader();

            if (reader.Read())
            {
                return (
                    reader.GetString(0),
                    reader.GetString(1)
                );
            }

            return null;
        }
    }
}
