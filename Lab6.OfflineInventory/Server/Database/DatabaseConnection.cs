
using Microsoft.Data.SqlClient;

namespace Lab6.Server.Database
{
    public static class DatabaseConnection
    {
        public static SqlConnection GetConnection()
        {
            // Lay chuoi ket noi tu bien moi truong Windows
            string? connectionString =
                Environment.GetEnvironmentVariable(
                    "OFFLINE_INVENTORY_CONNECTION_STRING"
                );

            // Kiem tra chuoi ket noi
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "Chua cau hinh chuoi ket noi SQL Server."
                );
            }

            // Tao va tra ve doi tuong ket noi
            return new SqlConnection(connectionString);
        }
    }
}
