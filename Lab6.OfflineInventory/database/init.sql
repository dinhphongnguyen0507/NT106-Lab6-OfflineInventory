-- 1. Tao database neu chua ton tai
IF DB_ID(N'OfflineInventoryDB') IS NULL
BEGIN
    CREATE DATABASE OfflineInventoryDB;
END
GO

-- 2. Chon database
USE OfflineInventoryDB;
GO

-- 3. Bang Branches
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
GO

-- 4. Bang Products (du lieu ton kho goc)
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
GO

-- 5. Bang InventoryTransactions (idempotent theo OperationId)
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
GO

-- 6. Bang ConflictLogs (ghi vet xung dot doi ten)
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
GO

-- 7. Du lieu mau ban dau (chi chen khi bang Products rong)
IF NOT EXISTS (SELECT 1 FROM dbo.Products)
BEGIN
    INSERT INTO dbo.Products (Sku, Name, Quantity, NameVersion, StockVersion, UpdatedAtUtc)
    VALUES
        ('SKU-100', N'But bi', 50, 1, 1, SYSUTCDATETIME()),
        ('SKU-101', N'Vo 200 trang', 100, 1, 1, SYSUTCDATETIME()),
        ('SKU-102', N'Thuoc ke 30cm', 80, 1, 1, SYSUTCDATETIME()),
        ('SKU-103', N'Tay chi', 120, 1, 1, SYSUTCDATETIME());
END
GO
