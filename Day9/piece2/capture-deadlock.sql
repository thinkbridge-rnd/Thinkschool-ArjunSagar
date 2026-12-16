SET NOCOUNT ON;

SELECT event_data
FROM sys.fn_xe_file_target_read_file(
    '/var/opt/mssql/log/system_health*.xel',
    NULL, NULL, NULL
)
WHERE object_name = 'xml_deadlock_report';
GO
