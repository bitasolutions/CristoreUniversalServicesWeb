-- Read-only server-level inventory; requires authorized msdb visibility.
-- May contain secrets in job commands. Store output outside source control and review before handover.
USE msdb;
SET NOCOUNT ON;
SELECT j.job_id,j.name,j.enabled,SUSER_SNAME(j.owner_sid) OwnerName,j.description,j.date_created,j.date_modified,
 s.step_id,s.step_name,s.subsystem,s.database_name,s.command,s.on_success_action,s.on_fail_action,s.retry_attempts,s.retry_interval,s.proxy_id
 FROM dbo.sysjobs j LEFT JOIN dbo.sysjobsteps s ON s.job_id=j.job_id ORDER BY j.name,s.step_id;
SELECT j.name JobName,sc.name ScheduleName,sc.enabled,sc.freq_type,sc.freq_interval,sc.freq_subday_type,
 sc.freq_subday_interval,sc.freq_relative_interval,sc.freq_recurrence_factor,sc.active_start_date,sc.active_end_date,
 sc.active_start_time,sc.active_end_time FROM dbo.sysjobs j JOIN dbo.sysjobschedules js ON js.job_id=j.job_id
 JOIN dbo.sysschedules sc ON sc.schedule_id=js.schedule_id ORDER BY j.name,sc.name;
SELECT proxy_id,name,enabled,description FROM dbo.sysproxies;
-- Also have the custodian export CREATE scripts for jobs/schedules via SSMS, inspect linked-server metadata,
-- and inventory Windows tasks/services/external writers. This does not extract usable proxy credentials.
