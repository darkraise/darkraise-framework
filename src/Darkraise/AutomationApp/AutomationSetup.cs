using System.Net;
using Darkraise.Automation;
using Darkraise.Automation.Ocr;
using Darkraise.AutomationApp.Notifications;
using Darkraise.AutomationApp.Ocr;
using Darkraise.AutomationApp.Options;
using Darkraise.DependencyInjection;
using Darkraise.Logging;
using Darkraise.Telegram;

namespace Darkraise.AutomationApp;

public static class AutomationSetup
{
    public static IServiceRegistry AddAutomation(
        this IServiceRegistry registry,
        AutomationOptions? automationOptions = null,
        AutomationOcrOptions? ocrOptions = null
    )
    {
        registry.AddAutomationCore();

        automationOptions ??= new AutomationOptions();
        registry.RegisterInstance(typeof(AutomationOptions), automationOptions);

        if (ocrOptions != null)
        {
            registry.RegisterInstance(typeof(AutomationOcrOptions), ocrOptions);
            registry.AddSingleton<OcrEngines>(r => new OcrEngines(r.GetRequiredService<AutomationOcrOptions>()));

            if (ocrOptions.GoogleApiKeys.Count > 0)
            {
                registry.AddSingleton<OcrGoogleCloudFactory>(r =>
                    new OcrGoogleCloudFactory(
                        r.GetRequiredService<ISimpleLoggerFactory>().CreateLogger<OcrGoogleCloudFactory>(),
                        ocrOptions.GoogleApiKeys
                    )
                );
            }
        }
        else
        {
            registry.AddSingleton<OcrEngines>(_ => new OcrEngines());
        }

        return registry;
    }

    public static IServiceRegistry AddEmailNotifier(this IServiceRegistry registry)
    {
        registry.AddSingleton<IScriptNotifier, EmailScriptNotifier>();
        return registry;
    }

    public static IServiceRegistry AddTelegramNotifier(this IServiceRegistry registry)
    {
        registry.AddSingleton<ITelegramBotClient>(r =>
        {
            var options = r.GetRequiredService<AutomationOptions>();
            if (string.IsNullOrEmpty(options.TelegramBotToken))
                throw new AutomationException("Telegram bot token is not configured in AutomationOptions.");

            IWebProxy? proxy = null;
            if (!string.IsNullOrEmpty(options.TelegramProxyAddress))
            {
                proxy = new WebProxy(
                    options.TelegramProxyAddress,
                    true,
                    null,
                    !string.IsNullOrEmpty(options.TelegramProxyUsername)
                        ? new NetworkCredential(options.TelegramProxyUsername, options.TelegramProxyPassword)
                        : null
                );
            }

            return new TelegramBotClient(new TelegramBotOptions
            {
                BotToken = options.TelegramBotToken,
                Proxy = proxy,
            });
        });

        registry.AddSingleton<IScriptNotifier, TelegramScriptNotifier>();
        return registry;
    }
}
