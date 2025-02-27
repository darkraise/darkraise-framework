namespace Darkraise.Logging;

public static class LogConfigurator
{
    public static void Default()
    {
        LogSettings.AllowMultipleFileLogWriter();
        LogSettings.UseFileLog(
            LogLevel.Error,
            config =>
            {
                 config
                    .StoreIn("logs")
                    .WithFileNamePattern("ERROR-{Timestamp:yyyyMMdd}{Extension}")
                    .WriteEvery(500)
                    .ArchiveLog(cfg =>
                    {
                         cfg.StoreIn(@"logs\archive")
                            .WithFileNamePattern("ERROR-{Timestamp:yyyyMMdd}{Extension}")
                            .LimitTo(30)
                            .Compress(true);
                    })
                    .LogOneLevelOnly(false);
            }
        );

        LogSettings.UseFileLog(
            LogLevel.All,
            config =>
            {
                 config
                    .StoreIn(@"logs")
                    .WithFileNamePattern("DEBUG-{Timestamp:yyyyMMdd}{Extension}")
                    .WriteEvery(3000)
                    .UseShortSource(true)
                    .IgnoreLevels(LogLevel.Error, LogLevel.Fatal);
            }
        );
    }
}
