-- Read-only evidence collection. Run against an authorized isolated legacy restore.
-- This inventory complements a full schema script; it is not a schema export.
SET NOCOUNT ON;
SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) ServerName,
 CONVERT(nvarchar(128),SERVERPROPERTY('ProductVersion')) ProductVersion,
 CONVERT(nvarchar(128),SERVERPROPERTY('Edition')) Edition, SYSUTCDATETIME() CapturedUtc;
SELECT name,compatibility_level,collation_name,is_read_committed_snapshot_on,snapshot_isolation_state_desc,
 is_broker_enabled,is_trustworthy_on FROM sys.databases WHERE database_id=DB_ID();
SELECT s.name SchemaName,o.name ObjectName,o.type_desc,o.create_date,o.modify_date,
 OBJECTPROPERTY(o.object_id,'IsEncrypted') IsEncrypted,m.definition
 FROM sys.objects o JOIN sys.schemas s ON s.schema_id=o.schema_id
 LEFT JOIN sys.sql_modules m ON m.object_id=o.object_id WHERE o.is_ms_shipped=0 ORDER BY s.name,o.type_desc,o.name;
SELECT s.name SchemaName,t.name TableName,c.column_id,c.name ColumnName,ty.name TypeName,c.max_length,
 c.precision,c.scale,c.is_nullable,c.is_identity,c.collation_name,dc.definition DefaultDefinition,cc.definition ComputedDefinition
 FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id
 JOIN sys.types ty ON ty.user_type_id=c.user_type_id LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
 LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
 ORDER BY s.name,t.name,c.column_id;
SELECT OBJECT_SCHEMA_NAME(i.object_id) SchemaName,OBJECT_NAME(i.object_id) TableName,i.name IndexName,i.type_desc,
 i.is_unique,i.is_primary_key,i.is_unique_constraint,i.filter_definition,ic.key_ordinal,ic.is_descending_key,
 ic.is_included_column,c.name ColumnName FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
 JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE OBJECTPROPERTY(i.object_id,'IsUserTable')=1
 ORDER BY SchemaName,TableName,IndexName,ic.index_column_id;
SELECT fk.name,OBJECT_SCHEMA_NAME(fk.parent_object_id) SchemaName,OBJECT_NAME(fk.parent_object_id) TableName,
 COL_NAME(fkc.parent_object_id,fkc.parent_column_id) ColumnName,OBJECT_SCHEMA_NAME(fk.referenced_object_id) ReferencedSchema,
 OBJECT_NAME(fk.referenced_object_id) ReferencedTable,COL_NAME(fkc.referenced_object_id,fkc.referenced_column_id) ReferencedColumn,
 fk.delete_referential_action_desc,fk.update_referential_action_desc,fk.is_disabled,fk.is_not_trusted
 FROM sys.foreign_keys fk JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id=fk.object_id;
SELECT OBJECT_SCHEMA_NAME(parent_object_id) SchemaName,OBJECT_NAME(parent_object_id) TableName,name,definition,is_disabled,is_not_trusted FROM sys.check_constraints;
SELECT name,parent_class_desc,OBJECT_SCHEMA_NAME(parent_id) ParentSchema,OBJECT_NAME(parent_id) ParentObject,is_disabled,OBJECT_DEFINITION(object_id) Definition FROM sys.triggers;
SELECT s.name SchemaName,q.name,q.start_value,q.increment,q.minimum_value,q.maximum_value,q.is_cycling FROM sys.sequences q JOIN sys.schemas s ON s.schema_id=q.schema_id;
SELECT SCHEMA_NAME(schema_id) SchemaName,name,base_object_name FROM sys.synonyms;
SELECT OBJECT_SCHEMA_NAME(referencing_id) SchemaName,OBJECT_NAME(referencing_id) ObjectName,referenced_server_name,referenced_database_name,referenced_schema_name,referenced_entity_name FROM sys.sql_expression_dependencies;
SELECT p.name PrincipalName,p.type_desc,dp.state_desc,dp.permission_name,dp.class_desc,OBJECT_SCHEMA_NAME(dp.major_id) ObjectSchema,OBJECT_NAME(dp.major_id) ObjectName FROM sys.database_permissions dp JOIN sys.database_principals p ON p.principal_id=dp.grantee_principal_id;
SELECT r.name RoleName,m.name MemberName FROM sys.database_role_members rm JOIN sys.database_principals r ON r.principal_id=rm.role_principal_id JOIN sys.database_principals m ON m.principal_id=rm.member_principal_id;
SELECT OBJECT_SCHEMA_NAME(t.object_id) SchemaName,t.name,SUM(p.rows) [RowCount] FROM sys.tables t JOIN sys.partitions p ON p.object_id=t.object_id AND p.index_id IN (0,1) GROUP BY t.object_id,t.name;
-- Null module definitions require checking permissions/encryption; absence of visible objects is not proof of absence.

