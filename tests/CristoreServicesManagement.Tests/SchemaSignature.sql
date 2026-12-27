-- One sorted line per dbo schema fact. Constraint and index names are left out (the desktop uses auto-numbered names).
-- Used by BaselineSchemaTests and to capture database/baseline/expected-dbo-schema.txt. Catalog views only; reads no rows.
SET NOCOUNT ON;
WITH cols AS (
    SELECT c.object_id, c.column_id, c.name,
        LOWER(TYPE_NAME(c.user_type_id)) COLLATE DATABASE_DEFAULT +
        CASE WHEN TYPE_NAME(c.user_type_id) IN ('varchar','char','varbinary','binary') THEN '(' + CASE WHEN c.max_length=-1 THEN 'max' ELSE CONVERT(varchar(10),c.max_length) END + ')'
             WHEN TYPE_NAME(c.user_type_id) IN ('nvarchar','nchar') THEN '(' + CASE WHEN c.max_length=-1 THEN 'max' ELSE CONVERT(varchar(10),c.max_length/2) END + ')'
             WHEN TYPE_NAME(c.user_type_id) IN ('decimal','numeric') THEN '(' + CONVERT(varchar(10),c.precision) + ',' + CONVERT(varchar(10),c.scale) + ')'
             WHEN TYPE_NAME(c.user_type_id) IN ('datetime2','time','datetimeoffset') THEN '(' + CONVERT(varchar(10),c.scale) + ')'
             ELSE '' END AS type_text,
        c.is_nullable, c.is_identity, c.is_computed, dc.definition AS default_text
    FROM sys.columns c
    LEFT JOIN sys.default_constraints dc ON dc.parent_object_id=c.object_id AND dc.parent_column_id=c.column_id
),
t AS (SELECT object_id, name FROM sys.tables WHERE schema_id=SCHEMA_ID(N'dbo') AND is_ms_shipped=0 AND name<>N'SchemaJournal'),
lines AS (
    SELECT 'T|' + t.name AS line FROM t
    UNION ALL
    SELECT 'C|' + t.name + '|' + c.name + '|' + c.type_text + '|' + CASE WHEN c.is_nullable=1 THEN 'null' ELSE 'not null' END
        + CASE WHEN c.is_identity=1 THEN '|identity' ELSE '' END + CASE WHEN c.is_computed=1 THEN '|computed' ELSE '' END
        + ISNULL('|default ' + c.default_text COLLATE DATABASE_DEFAULT, '')
    FROM t JOIN cols c ON c.object_id=t.object_id
    UNION ALL
    SELECT CASE WHEN i.is_primary_key=1 THEN 'K|' WHEN i.is_unique=1 THEN 'U|' ELSE 'I|' END + t.name + '|'
        + STUFF((SELECT ',' + c.name + CASE WHEN ic.is_descending_key=1 THEN ' desc' ELSE '' END FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
                 WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=0 ORDER BY ic.key_ordinal FOR XML PATH('')), 1, 1, '')
        + ISNULL('|include ' + STUFF((SELECT ',' + c.name FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
                 WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=1 ORDER BY c.name FOR XML PATH('')), 1, 1, ''), '')
        + ISNULL('|where ' + i.filter_definition COLLATE DATABASE_DEFAULT, '')
    FROM t JOIN sys.indexes i ON i.object_id=t.object_id WHERE i.type>0
    UNION ALL
    SELECT 'F|' + t.name + '|' + STUFF((SELECT ',' + COL_NAME(fc.parent_object_id, fc.parent_column_id) FROM sys.foreign_key_columns fc WHERE fc.constraint_object_id=fk.object_id ORDER BY fc.constraint_column_id FOR XML PATH('')), 1, 1, '')
        + '|' + OBJECT_NAME(fk.referenced_object_id) + '|' + STUFF((SELECT ',' + COL_NAME(fc.referenced_object_id, fc.referenced_column_id) FROM sys.foreign_key_columns fc WHERE fc.constraint_object_id=fk.object_id ORDER BY fc.constraint_column_id FOR XML PATH('')), 1, 1, '')
        + '|' + fk.delete_referential_action_desc COLLATE DATABASE_DEFAULT + '|' + fk.update_referential_action_desc COLLATE DATABASE_DEFAULT
    FROM t JOIN sys.foreign_keys fk ON fk.parent_object_id=t.object_id
    UNION ALL
    SELECT 'CK|' + t.name + '|' + ck.definition COLLATE DATABASE_DEFAULT FROM t JOIN sys.check_constraints ck ON ck.parent_object_id=t.object_id
    UNION ALL
    SELECT 'TR|' + OBJECT_NAME(tr.parent_id) + '|' + tr.name FROM sys.triggers tr JOIN t ON t.object_id=tr.parent_id
    UNION ALL
    SELECT CASE o.type WHEN 'P' THEN 'P|' WHEN 'V' THEN 'V|' ELSE 'FN|' END + o.name FROM sys.objects o
    WHERE o.schema_id=SCHEMA_ID(N'dbo') AND o.is_ms_shipped=0 AND o.type IN ('P','V','FN','IF','TF')
)
SELECT CONVERT(nvarchar(4000), line) AS line INTO #signature FROM lines;
SELECT line FROM #signature ORDER BY line COLLATE Latin1_General_BIN2;
DROP TABLE #signature;
