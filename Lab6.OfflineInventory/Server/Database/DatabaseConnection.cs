using Microsoft.Data.SqlClient;

namespace Lab6.Server.Database
{
    public static class DatabaseConnection
    {
        public const string DefaultConnectionString =
            @"Server=(localdb)\MSSQLLocalDB;Database=OfflineInventoryDB;Trusted_Connection=True;TrustServerCertificate=True;";

        private static string? _configuredConnectionString;

        /// <summary>
        /// Overrides the connection string (used by integration tests or custom hosting).
        /// </summary>
        public static void ConfigureConnectionString(string? connectionString)
        {
            _configuredConnectionString = string.IsNullOrWhiteSpace(connectionString)
                ? null
                : connectionString.Trim();
        }

        /// <summary>
        /// Resolves the active SQL Server connection string from override, environment variable, or LocalDB default.
        /// </summary>
        public static string GetConnectionString()
        {
            if (!string.IsNullOrWhiteSpace(_configuredConnectionString))
            {
                return _configuredConnectionString;
            }

            string? envConnectionString = Environment.GetEnvironmentVariable("OFFLINE_INVENTORY_CONNECTION_STRING");
            if (!string.IsNullOrWhiteSpace(envConnectionString))
            {
                return envConnectionString.Trim();
            }

            return DefaultConnectionString;
        }

        public static SqlConnection GetConnection()
        {
            return new SqlConnection(GetConnectionString());
        }

        /// <summary>
        /// Ensures the target database, schema tables, and initial seed products exist.
        /// </summary>
        public static void EnsureDatabaseAndSchema()
        {
            string targetConnectionString = GetConnectionString();
            var builder = new SqlConnectionStringBuilder(targetConnectionString);
            string databaseName = string.IsNullOrWhiteSpace(builder.InitialCatalog)
                ? "OfflineInventoryDB"
                : builder.InitialCatalog;

            var masterBuilder = new SqlConnectionStringBuilder(targetConnectionString)
            {
                InitialCatalog = "master"
            };

            using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
            {
                masterConn.Open();
                string escapedDbName = databaseName.Replace("]", "]]");
                using var createDbCmd = new SqlCommand(
                    $"""
                    IF DB_ID(@DbName) IS NULL
                    BEGIN
                        CREATE DATABASE [{escapedDbName}];
                    END
                    """,
                    masterConn);
                createDbCmd.Parameters.Add("@DbName", System.Data.SqlDbType.NVarChar, 128).Value = databaseName;
                createDbCmd.ExecuteNonQuery();
            }

            using var conn = new SqlConnection(targetConnectionString);
            conn.Open();

            const string schemaSql = """
                IF OBJECT_ID(N'dbo.Branches', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Branches
                    (
                        BranchId VARCHAR(50) NOT NULL,
                        BranchName NVARCHAR(100) NOT NULL,
                        CreatedAt DATETIME2 NOT NULL
                            CONSTRAINT DF_Branches_CreatedAt DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT PK_Branches PRIMARY KEY (BranchId)
                    );
                END

                IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.Products
                    (
                        Sku VARCHAR(50) NOT NULL,
                        Name NVARCHAR(200) NOT NULL,
                        Quantity INT NOT NULL,
                        NameVersion INT NOT NULL CONSTRAINT DF_Products_NameVersion DEFAULT 1,
                        StockVersion INT NOT NULL CONSTRAINT DF_Products_StockVersion DEFAULT 1,
                        UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Products_UpdatedAtUtc DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT PK_Products PRIMARY KEY (Sku)
                    );
                END

                IF OBJECT_ID(N'dbo.InventoryTransactions', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.InventoryTransactions
                    (
                        OperationId VARCHAR(64) NOT NULL,
                        BranchId VARCHAR(50) NOT NULL,
                        Sku VARCHAR(50) NOT NULL,
                        OperationType VARCHAR(30) NOT NULL,
                        QuantityDelta INT NOT NULL,
                        NewName NVARCHAR(200) NULL,
                        Note NVARCHAR(250) NULL,
                        CreatedAtUtc DATETIME2 NOT NULL,
                        AppliedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_InventoryTransactions_AppliedAtUtc DEFAULT SYSUTCDATETIME(),
                        CONSTRAINT PK_InventoryTransactions PRIMARY KEY (OperationId)
                    );

                    CREATE INDEX IX_InventoryTransactions_BranchId_AppliedAtUtc
                        ON dbo.InventoryTransactions (BranchId, AppliedAtUtc DESC);
                END

                IF OBJECT_ID(N'dbo.ConflictLogs', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.ConflictLogs
                    (
                        ConflictId VARCHAR(64) NOT NULL,
                        OperationId VARCHAR(64) NOT NULL,
                        BranchId VARCHAR(50) NOT NULL,
                        Sku VARCHAR(50) NOT NULL,
                        ClientProposedName NVARCHAR(200) NOT NULL,
                        ServerCurrentName NVARCHAR(200) NOT NULL,
                        BaseNameVersion INT NOT NULL,
                        ServerNameVersion INT NOT NULL,
                        Status VARCHAR(20) NOT NULL,
                        Resolution VARCHAR(30) NULL,
                        WinningName NVARCHAR(200) NULL,
                        ResolvedByBranchId VARCHAR(50) NULL,
                        DetectedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_ConflictLogs_DetectedAtUtc DEFAULT SYSUTCDATETIME(),
                        ResolvedAtUtc DATETIME2 NULL,
                        CONSTRAINT PK_ConflictLogs PRIMARY KEY (ConflictId),
                        CONSTRAINT UQ_ConflictLogs_OperationId UNIQUE (OperationId)
                    );
                END

                IF NOT EXISTS (SELECT 1 FROM dbo.Products)
                BEGIN
                    INSERT INTO dbo.Products (Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc)
                    VALUES
                        ('SKU-100', N'But bi', 50, 1, 1, SYSUTCDATETIME()),
                        ('SKU-101', N'Vo 200 trang', 100, 1, 1, SYSUTCDATETIME()),
                        ('SKU-102', N'Thuoc ke 30cm', 80, 1, 1, SYSUTCDATETIME()),
                        ('SKU-103', N'Tay chi', 120, 1, 1, SYSUTCDATETIME());
                END
                """;

            using var schemaCmd = new SqlCommand(schemaSql, conn);
            schemaCmd.ExecuteNonQuery();
        }
    }
}
