using Microsoft.Extensions.Logging;
using Jourma.Services; // <--- ADD THIS
using Jourma.Components; // Assuming your layout is here
using Microsoft.EntityFrameworkCore;

namespace Jourma
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                });

            builder.Services.AddMauiBlazorWebView();

#if DEBUG
    		builder.Services.AddBlazorWebViewDeveloperTools();
    		builder.Logging.AddDebug();
#endif
            // JournalService and AuthService will be registered as scoped after DbContext
            // Register EF DbContext and services
            var folder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            var dbPath = System.IO.Path.Combine(folder, "jourma_ef.db3");
            builder.Services.AddDbContext<Data.AppDbContext>(options => options.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddScoped<IJournalService, JournalService>();
            builder.Services.AddScoped<IAuthService, AuthService>();
            // ThemeService depends on AppDbContext and ILogger, register as scoped
            builder.Services.AddScoped<IThemeService, ThemeService>();
            builder.Services.AddSingleton<IPdfService, PdfService>();
            var app = builder.Build();

            // Ensure database is created at startup to avoid Sqlite exceptions during DI activation
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Data.AppDbContext>();
                db.Database.EnsureCreated();

                // Defensive startup patch: ensure TagsSerialized column exists and no rows contain NULL/empty values
                try
                {
                    // Add column if missing (will fail harmlessly if exists)
                    db.Database.ExecuteSqlRaw("ALTER TABLE JournalEntries ADD COLUMN TagsSerialized TEXT NOT NULL DEFAULT '[]'");
                }
                catch { }

            // Register global exception handlers to log and observe unhandled exceptions coming from tasks
            try
            {
                AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
                {
                    try
                    {
                        var ex = args.ExceptionObject as Exception;
                        var logger = app.Services.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger("Global");
                        logger?.LogError(ex, "Unhandled domain exception");
                    }
                    catch { }
                };

                TaskScheduler.UnobservedTaskException += (sender, args) =>
                {
                    try
                    {
                        var logger = app.Services.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger("Global");
                        logger?.LogError(args.Exception, "Unobserved task exception");
                        args.SetObserved();
                    }
                    catch { }
                };
            }
            catch { }
                try
                {
                    // Ensure non-null serialized tags
                    db.Database.ExecuteSqlRaw("UPDATE JournalEntries SET TagsSerialized = '[]' WHERE TagsSerialized IS NULL OR TagsSerialized = ''");
                }
                catch { }
                try
                {
                    // If a legacy `Tags` column exists, copy values into `TagsSerialized` where needed
                    db.Database.ExecuteSqlRaw("UPDATE JournalEntries SET TagsSerialized = Tags WHERE (TagsSerialized IS NULL OR TagsSerialized = '') AND (Tags IS NOT NULL AND Tags <> '')");
                }
                catch { }

                // Session will be restored lazily by AuthService when first needed
            }
            catch { }

            return app;
        }
    }
}
