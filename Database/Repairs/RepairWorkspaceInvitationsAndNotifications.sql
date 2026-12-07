-- Run as one batch in TaskFlowFP. The final SELECT can also be run independently.
-- WorkspaceInvitation.Status and both CreatedAt values are supplied by the application.
IF @@TRANCOUNT <> 0 OR (2 & @@OPTIONS) <> 0
BEGIN
    RAISERROR ('Run the repair in a session with autocommit enabled and no open transaction.', 16, 1);
    RETURN;
END;

SET XACT_ABORT ON;
BEGIN TRY
    IF DB_NAME() <> N'TaskFlowFP'
        THROW 51000, 'Select TaskFlowFP before running this repair.', 1;
    IF ISNULL(HAS_PERMS_BY_NAME(N'dbo', N'SCHEMA', N'VIEW DEFINITION'), 0) <> 1
        THROW 51001, 'The repair requires visibility of dbo object definitions.', 1;

    BEGIN TRANSACTION;
    DECLARE @lockResult int;
    EXEC @lockResult = sys.sp_getapplock
        @Resource = N'TaskFlow.RepairWorkspaceInvitationsAndNotifications',
        @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
    IF @lockResult < 0
        THROW 51002, 'Could not acquire the repair lock. Retry after the other repair finishes.', 1;

    DECLARE @problem nvarchar(2048);
    SELECT TOP (1) @problem = CONCAT(N'Expected dbo.', p.name, N' with an enabled, single-column int primary key on Id.')
    FROM (VALUES (N'Workspaces'), (N'AspNetUsers')) AS p(name)
    WHERE NOT EXISTS (
        SELECT 1
        FROM sys.tables AS t
        JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.is_primary_key = 1
        JOIN sys.index_columns AS k ON k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal = 1
        JOIN sys.columns AS c ON c.object_id = k.object_id AND c.column_id = k.column_id
        WHERE t.schema_id = SCHEMA_ID(N'dbo') AND t.name = p.name
          AND i.is_disabled = 0 AND c.name = N'Id' AND c.user_type_id = TYPE_ID(N'int') AND c.is_nullable = 0
          AND NOT EXISTS (SELECT 1 FROM sys.index_columns AS other
                          WHERE other.object_id = i.object_id AND other.index_id = i.index_id AND other.key_ordinal > 1)
    );
    IF @problem IS NOT NULL THROW 51003, @problem, 1;

    DECLARE @targets TABLE (table_name sysname PRIMARY KEY, object_id int NULL);
    INSERT @targets VALUES
        (N'WorkspaceInvitations', OBJECT_ID(N'dbo.WorkspaceInvitations')),
        (N'Notifications', OBJECT_ID(N'dbo.Notifications'));

    SELECT TOP (1) @problem = CONCAT(N'Expected an ordinary dbo.', t.table_name, N' table. Inspect the existing object and constraints.')
    FROM @targets AS t
    LEFT JOIN sys.tables AS st ON st.object_id = t.object_id
    WHERE t.object_id IS NOT NULL AND (
        st.object_id IS NULL OR st.is_external = 1 OR st.is_memory_optimized = 1 OR st.temporal_type <> 0
        OR EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = t.object_id)
        OR EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id = t.object_id AND parent_class = 1)
    );
    IF @problem IS NOT NULL THROW 51004, @problem, 1;

    -- sys.columns.max_length is measured in bytes. datetime2(7) occupies eight bytes.
    DECLARE @columns TABLE (table_name sysname, column_name sysname, type_name sysname, bytes smallint, nullable bit);
    INSERT @columns VALUES
        ('WorkspaceInvitations', 'Id',              'int',        4, 0),
        ('WorkspaceInvitations', 'Email',           'nvarchar', 500, 0),
        ('WorkspaceInvitations', 'WorkspaceId',     'int',        4, 0),
        ('WorkspaceInvitations', 'InvitedByUserId', 'int',        4, 0),
        ('WorkspaceInvitations', 'Status',          'nvarchar',  60, 0),
        ('WorkspaceInvitations', 'CreatedAt',       'datetime2',  8, 0),
        ('Notifications',        'Id',              'int',        4, 0),
        ('Notifications',        'UserId',          'int',        4, 0),
        ('Notifications',        'WorkspaceId',     'int',        4, 1),
        ('Notifications',        'Title',           'nvarchar', 300, 0),
        ('Notifications',        'Message',         'nvarchar',2000, 0),
        ('Notifications',        'Type',            'nvarchar', 100, 0),
        ('Notifications',        'RelatedUrl',      'nvarchar',1000, 1),
        ('Notifications',        'IsRead',          'bit',        1, 0),
        ('Notifications',        'CreatedAt',       'datetime2',  8, 0);

    ;WITH expected AS (
        SELECT c.* FROM @columns AS c JOIN @targets AS t ON t.table_name = c.table_name WHERE t.object_id IS NOT NULL
    ), actual AS (
        SELECT t.table_name, c.*, id.seed_value, id.increment_value, id.is_not_for_replication
        FROM @targets AS t JOIN sys.columns AS c ON c.object_id = t.object_id
        LEFT JOIN sys.identity_columns AS id ON id.object_id = c.object_id AND id.column_id = c.column_id
    )
    SELECT TOP (1) @problem = CONCAT(N'Incompatible or missing column dbo.', COALESCE(e.table_name, a.table_name),
                                      N'.', COALESCE(e.column_name, a.name), N'.')
    FROM expected AS e FULL JOIN actual AS a ON a.table_name = e.table_name AND a.name = e.column_name
    WHERE e.column_name IS NULL OR a.name IS NULL OR a.user_type_id <> TYPE_ID(e.type_name)
       OR a.max_length <> e.bytes OR a.is_nullable <> e.nullable
       OR (e.type_name = N'datetime2' AND a.scale <> 7)
       OR (e.type_name = N'nvarchar' AND a.collation_name <> CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), 'Collation')))
       OR a.is_identity <> CASE WHEN e.column_name = N'Id' THEN 1 ELSE 0 END
       OR (a.is_identity = 1 AND (CONVERT(bigint, a.seed_value) <> 1 OR CONVERT(bigint, a.increment_value) <> 1 OR a.is_not_for_replication = 1))
       OR a.is_computed = 1 OR a.is_sparse = 1 OR a.is_hidden = 1 OR a.is_masked = 1 OR a.encryption_type IS NOT NULL
       OR a.generated_always_type <> 0 OR a.default_object_id <> 0 OR a.rule_object_id <> 0;
    IF @problem IS NOT NULL THROW 51005, @problem, 1;

    -- Each foreign key has exactly one supporting nonunique index.
    DECLARE @relations TABLE (table_name sysname, column_name sysname, parent_name sysname, delete_action tinyint);
    INSERT @relations VALUES
        ('WorkspaceInvitations', 'WorkspaceId',     'Workspaces',  1), -- CASCADE
        ('WorkspaceInvitations', 'InvitedByUserId', 'AspNetUsers', 0), -- NO ACTION
        ('Notifications',        'UserId',          'AspNetUsers', 1),
        ('Notifications',        'WorkspaceId',     'Workspaces',  2); -- SET NULL

    ;WITH expected AS (
        SELECT t.object_id, CONCAT('PK_', t.table_name) AS name, N'Id' AS column_name, 1 AS pk
        FROM @targets AS t WHERE t.object_id IS NOT NULL
        UNION ALL
        SELECT t.object_id, CONCAT('IX_', r.table_name, '_', r.column_name), r.column_name, 0
        FROM @relations AS r JOIN @targets AS t ON t.table_name = r.table_name WHERE t.object_id IS NOT NULL
    ), actual AS (
        SELECT i.* FROM sys.indexes AS i JOIN @targets AS t ON t.object_id = i.object_id WHERE i.index_id > 0
    )
    SELECT TOP (1) @problem = CONCAT(N'Incompatible or missing index dbo.', OBJECT_NAME(COALESCE(e.object_id, a.object_id)),
                                      N'.', COALESCE(e.name, a.name), N'.')
    FROM expected AS e FULL JOIN actual AS a ON a.object_id = e.object_id AND a.name = e.name
    WHERE e.name IS NULL OR a.name IS NULL OR a.is_primary_key <> e.pk OR a.is_unique <> e.pk
       OR a.type <> CASE WHEN e.pk = 1 THEN 1 ELSE 2 END -- clustered PK, nonclustered secondary indexes
       OR a.is_disabled = 1 OR a.is_hypothetical = 1 OR a.has_filter = 1 OR a.ignore_dup_key = 1
       OR NOT EXISTS (SELECT 1 FROM sys.index_columns AS k WHERE k.object_id = a.object_id AND k.index_id = a.index_id
                      AND k.key_ordinal = 1 AND k.is_descending_key = 0 AND COL_NAME(k.object_id, k.column_id) = e.column_name)
       OR EXISTS (SELECT 1 FROM sys.index_columns AS k WHERE k.object_id = a.object_id AND k.index_id = a.index_id
                  AND (k.key_ordinal > 1 OR k.is_included_column = 1));
    IF @problem IS NOT NULL THROW 51006, @problem, 1;

    ;WITH expected AS (
        SELECT t.object_id, CONCAT('FK_', r.table_name, '_', r.parent_name, '_', r.column_name) AS name,
               r.column_name, r.parent_name, r.delete_action
        FROM @relations AS r JOIN @targets AS t ON t.table_name = r.table_name WHERE t.object_id IS NOT NULL
    ), actual AS (
        SELECT f.* FROM sys.foreign_keys AS f JOIN @targets AS t ON t.object_id = f.parent_object_id
    )
    SELECT TOP (1) @problem = CONCAT(N'Incompatible or missing foreign key ', COALESCE(e.name, a.name), N'.')
    FROM expected AS e FULL JOIN actual AS a ON a.parent_object_id = e.object_id AND a.name = e.name
    WHERE e.name IS NULL OR a.name IS NULL OR a.referenced_object_id <> OBJECT_ID(N'dbo.' + e.parent_name)
       OR a.delete_referential_action <> e.delete_action OR a.update_referential_action <> 0
       OR a.is_disabled = 1 OR a.is_not_trusted = 1 OR a.is_not_for_replication = 1
       OR NOT EXISTS (SELECT 1 FROM sys.foreign_key_columns AS k WHERE k.constraint_object_id = a.object_id
                      AND k.constraint_column_id = 1 AND COL_NAME(k.parent_object_id, k.parent_column_id) = e.column_name
                      AND COL_NAME(k.referenced_object_id, k.referenced_column_id) = N'Id')
       OR EXISTS (SELECT 1 FROM sys.foreign_key_columns AS k WHERE k.constraint_object_id = a.object_id AND k.constraint_column_id > 1);
    IF @problem IS NOT NULL THROW 51007, @problem, 1;

    -- Compile each DDL batch only after its preflight succeeds, within this transaction and error handler.
    IF EXISTS (SELECT 1 FROM @targets WHERE table_name = N'WorkspaceInvitations' AND object_id IS NULL)
        EXEC sys.sp_executesql N'
            CREATE TABLE dbo.WorkspaceInvitations (
                Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WorkspaceInvitations PRIMARY KEY CLUSTERED,
                Email nvarchar(250) NOT NULL,
                WorkspaceId int NOT NULL,
                InvitedByUserId int NOT NULL,
                Status nvarchar(30) NOT NULL,
                CreatedAt datetime2(7) NOT NULL,
                CONSTRAINT FK_WorkspaceInvitations_Workspaces_WorkspaceId FOREIGN KEY (WorkspaceId)
                    REFERENCES dbo.Workspaces (Id) ON DELETE CASCADE,
                CONSTRAINT FK_WorkspaceInvitations_AspNetUsers_InvitedByUserId FOREIGN KEY (InvitedByUserId)
                    REFERENCES dbo.AspNetUsers (Id) ON DELETE NO ACTION
            );
            CREATE INDEX IX_WorkspaceInvitations_WorkspaceId ON dbo.WorkspaceInvitations (WorkspaceId);
            CREATE INDEX IX_WorkspaceInvitations_InvitedByUserId ON dbo.WorkspaceInvitations (InvitedByUserId);';

    IF EXISTS (SELECT 1 FROM @targets WHERE table_name = N'Notifications' AND object_id IS NULL)
        EXEC sys.sp_executesql N'
            CREATE TABLE dbo.Notifications (
                Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY CLUSTERED,
                UserId int NOT NULL,
                WorkspaceId int NULL,
                Title nvarchar(150) NOT NULL,
                Message nvarchar(1000) NOT NULL,
                [Type] nvarchar(50) NOT NULL,
                RelatedUrl nvarchar(500) NULL,
                IsRead bit NOT NULL,
                CreatedAt datetime2(7) NOT NULL,
                CONSTRAINT FK_Notifications_AspNetUsers_UserId FOREIGN KEY (UserId)
                    REFERENCES dbo.AspNetUsers (Id) ON DELETE CASCADE,
                CONSTRAINT FK_Notifications_Workspaces_WorkspaceId FOREIGN KEY (WorkspaceId)
                    REFERENCES dbo.Workspaces (Id) ON DELETE SET NULL
            );
            CREATE INDEX IX_Notifications_UserId ON dbo.Notifications (UserId);
            CREATE INDEX IX_Notifications_WorkspaceId ON dbo.Notifications (WorkspaceId);';

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

-- Standalone read-only verification. Expect four rows in TaskFlowFP.
-- Every row should show the table, its PK, the named index and FK, and the expected delete action.
;WITH expected(table_name, column_name, parent_name, expected_delete) AS (
    SELECT * FROM (VALUES
        ('WorkspaceInvitations', 'WorkspaceId',     'Workspaces',  'CASCADE'),
        ('WorkspaceInvitations', 'InvitedByUserId', 'AspNetUsers', 'NO_ACTION'),
        ('Notifications',        'UserId',          'AspNetUsers', 'CASCADE'),
        ('Notifications',        'WorkspaceId',     'Workspaces',  'SET_NULL')
    ) AS r(table_name, column_name, parent_name, expected_delete)
)
SELECT DB_NAME() AS database_name, e.table_name, t.object_id AS table_id, pk.name AS primary_key,
       e.column_name, i.name AS supporting_index, COL_NAME(i.object_id, ik.column_id) AS index_column,
       i.is_disabled AS index_disabled, f.name AS foreign_key, COL_NAME(t.object_id, fk.parent_column_id) AS fk_column,
       OBJECT_SCHEMA_NAME(f.referenced_object_id) AS parent_schema, OBJECT_NAME(f.referenced_object_id) AS parent_table,
       COL_NAME(f.referenced_object_id, fk.referenced_column_id) AS parent_column,
       e.expected_delete, f.delete_referential_action_desc AS actual_delete, f.is_disabled AS fk_disabled,
       f.is_not_trusted AS fk_untrusted
FROM expected AS e
LEFT JOIN sys.tables AS t ON t.schema_id = SCHEMA_ID(N'dbo') AND t.name = e.table_name
LEFT JOIN sys.indexes AS pk ON pk.object_id = t.object_id AND pk.is_primary_key = 1
LEFT JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.name = CONCAT('IX_', e.table_name, '_', e.column_name)
LEFT JOIN sys.index_columns AS ik ON ik.object_id = i.object_id AND ik.index_id = i.index_id AND ik.key_ordinal = 1
LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = t.object_id AND f.name = CONCAT('FK_', e.table_name, '_', e.parent_name, '_', e.column_name)
LEFT JOIN sys.foreign_key_columns AS fk ON fk.constraint_object_id = f.object_id AND fk.constraint_column_id = 1
ORDER BY e.table_name, e.column_name;
