
-- 1. Tao database neu chua ton tai
IF DB_ID(N'OfflineInventoryDB') IS NULL
BEGIN
    CREATE DATABASE OfflineInventoryDB;
END
GO

-- 2. Chon database
USE OfflineInventoryDB;
GO

-- 3. Tao bang Branches neu chua ton tai
IF OBJECT_ID(N'dbo.Branches', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Branches
    (
        BranchId VARCHAR(50) NOT NULL,
        BranchName NVARCHAR(100) NOT NULL,
        CreatedAt DATETIME2 NOT NULL
            CONSTRAINT DF_Branches_CreatedAt
            DEFAULT SYSUTCDATETIME(),

        CONSTRAINT PK_Branches
            PRIMARY KEY (BranchId)
    );
END
GO

-- 4. Kiem tra bang Branches
SELECT * FROM dbo.Branches;
GO
