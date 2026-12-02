using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.ResponseCompression;
using OperatorCertificationRecord.Web.Filters;
using OperatorCertificationRecord.Web.Services;
using OperatorCertificationRecord.Web.Services.Authentication;
using OperatorCertificationRecord.Web.Services.Logging;
using QuestPDF.Infrastructure;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

// Configure Serilog before anything else
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithEnvironmentName()
    .Enrich.WithThreadId()
    .Enrich.WithProperty("Application", "OperatorCertificationRecord")
    // Console: Simple, clean format for easy reading
    .WriteTo.Console(
        outputTemplate: "{Timestamp:HH:mm:ss} {Level:u3} | {Message:lj}{NewLine}{Exception}")
    // File: Detailed log with all properties (for debugging)
    .WriteTo.File(
        path: "logs/app-.log",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 30,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] [{RequestId}] {Message:lj}{NewLine}{Exception}")
    // JSON File: Structured logs for log analysis tools
    .WriteTo.File(
        new CompactJsonFormatter(),
        path: "logs/app-.json",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14)
    .CreateLogger();

try
{
    Log.Information("Starting OperatorCertificationRecord Web Application...");

    var migrateAccessRoles = args.Contains("--migrate-access-roles", StringComparer.Ordinal);
    var builder = WebApplication.CreateBuilder(args.Where(argument => argument != "--migrate-access-roles").ToArray());
    if (migrateAccessRoles)
    {
        var imported = RoleActivitySqlMigration.Apply(builder.Configuration,
            builder.Configuration["DeveloperRoles:StorePath"] ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "developers.json"),
            builder.Configuration["AdminRoles:StorePath"] ?? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "admins.json"));
        Log.Information("SQL access roles {Status}. Developers: {Developers}; administrators: {Administrators}",
            imported.Imported ? "imported" : "already initialized", imported.DeveloperCount, imported.AdminCount);
        return;
    }
    
    // Use Serilog as the logging provider
    builder.Host.UseSerilog();

    // Configure persistent data protection keys (survives container restarts)
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo("/app/dataprotection"))
        .SetApplicationName("OperatorCertificationRecord");

    // Add services to the container
    builder.Services.AddRazorPages();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddSingleton<WebActivityContextFactory>();
    builder.Services.AddSingleton<WebActivityCommands>();
    builder.Services.AddScoped<WebActivityWriter>();
    builder.Services.AddScoped<IWebActivityReader, WebActivityReader>();
    builder.Services.AddScoped<WebActivityAccessRecorder>();
    builder.Services.AddScoped<OperatorCertificationRecord.Web.Filters.WebActivityPageFilter>();
    builder.Services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options =>
        options.Filters.AddService<OperatorCertificationRecord.Web.Filters.WebActivityPageFilter>(-2000));
    builder.Services.AddSingleton<RoleActivityJournal>();
    builder.Services.AddSingleton<IRoleActivitySink, RoleActivitySqlSink>();
    builder.Services.AddHostedService<RoleActivityDispatcher>();
    builder.Services.AddScoped<RecoveryActivityImporter>();
    builder.Services.AddControllers();
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy<string, GuestReportRateLimit>(GuestReportRateLimit.Name);
    });
    builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.MultipartBodyLengthLimit = 70L * 1024 * 1024);
    builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 70L * 1024 * 1024);
    builder.Services.AddSession(options =>
        SessionCookiePolicy.Configure(options, builder.Environment, builder.Configuration));
    builder.Services.AddScoped<ILoginAccountStore, SqlLoginAccountStore>();
    builder.Services.AddScoped<IRememberedLoginStore, SqlRememberedLoginStore>();
    builder.Services.AddSingleton<LoginSessionWriter>();
    builder.Services.AddScoped<RememberedLoginService>();

    // Add Logging Service (singleton for in-memory log storage)
    builder.Services.AddSingleton<LoggingService>();

    // Role membership and its audit outbox share the configured SQL authority.
    builder.Services.AddSingleton<AdminService>();
    builder.Services.AddSingleton<DeveloperRoleService>();
    builder.Services.AddScoped<OperatorCertificationRecord.Web.Filters.AdminOnlyFilter>();
    builder.Services.AddScoped<OperatorCertificationRecord.Web.Filters.DeveloperOnlyFilter>();
    builder.Services.AddScoped<OperatorCertificationRecord.Web.Filters.AdminOrDeveloperFilter>();
    builder.Services.AddScoped<OperatorCertificationRecord.Web.Filters.UpdateUserAccessFilter>();

    // Add database services
    builder.Services.AddSingleton<IConfiguration>(builder.Configuration);
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddScoped<IReadinessProbe, SqlReadinessProbe>();
    builder.Services.AddScoped<EmployeeService>();
    builder.Services.AddScoped<EmployeePhotoStorageService>();
    builder.Services.AddSingleton(new OperatorCertificationRecord.FileStorage.FileStorageOptions(
        builder.Configuration.GetValue<bool>("FileStorage:ReadSqlEnabled"),
        builder.Configuration.GetValue<bool>("FileStorage:WriteSqlEnabled"),
        builder.Configuration.GetSection("FileStorage:PilotEmployeeCodes").Get<string[]>(),
        builder.Configuration.GetValue<long?>("FileStorage:MaxPhotoBytes") ?? 5242880,
        builder.Configuration.GetValue<long?>("FileStorage:MaxCertificateBytes") ?? 67108864));
    builder.Services.AddScoped(sp => new OperatorCertificationRecord.FileStorage.SqlEmployeeFileRepository(
        () => new System.Data.SqlClient.SqlConnection(builder.Configuration.GetConnectionString("DefaultConnection"))));
    builder.Services.AddScoped<OperatorCertificationRecord.FileStorage.IEmployeeFileRepository>(
        sp => sp.GetRequiredService<OperatorCertificationRecord.FileStorage.SqlEmployeeFileRepository>());
    builder.Services.AddScoped(sp => new OperatorCertificationRecord.FileStorage.EmployeeFileService(
        sp.GetRequiredService<OperatorCertificationRecord.FileStorage.SqlEmployeeFileRepository>(),
        () => new System.Data.SqlClient.SqlConnection(builder.Configuration.GetConnectionString("DefaultConnection")),
        sp.GetRequiredService<OperatorCertificationRecord.FileStorage.FileStorageOptions>()));
    builder.Services.AddScoped<WebEmployeeFileStorage>();
    builder.Services.AddScoped<EmployeeCertificateStorageService>();
    builder.Services.AddScoped<DepartmentService>();
    builder.Services.AddScoped<SectionService>();
    builder.Services.AddScoped<WorkshopService>();
    builder.Services.AddScoped<IAdminCatalogStore, SqlAdminCatalogStore>();
    builder.Services.AddScoped<IAdminCatalogService, AdminCatalogService>();
    builder.Services.AddScoped<IBulkEmployeeStore, BulkEmployeeSqlStore>();
    builder.Services.AddScoped<BulkEmployeeService>();
    builder.Services.AddScoped<IMissingFileStore, MissingFileSqlStore>();
    builder.Services.AddScoped<IMissingFileAccess, MissingFileAccess>();
    builder.Services.AddScoped<IMissingFileProbe, MissingFileProbe>();
    builder.Services.AddScoped<IMissingFileService, MissingFileService>();
    builder.Services.AddScoped<ISkillRecoveryFileSource, SkillRecoveryFileSource>();
    builder.Services.AddScoped<SkillRecoveryFiles>();
    builder.Services.AddSingleton<SkillRecoveryPdfUploads>();
    builder.Services.AddScoped<ISkillRecoveryStore, SkillRecoverySqlStore>();
    builder.Services.AddScoped<SkillRecoveryService>();
    builder.Services.AddScoped<JobGradeService>();
    builder.Services.AddScoped<OperatorTrainingService>();
    builder.Services.AddScoped<PdfExportService>();
    builder.Services.AddScoped<ReportBuilderService>();
    builder.Services.AddScoped<ReportAutomationService>();
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<IDashboardCacheService, DashboardCacheService>();
    builder.Services.AddHostedService<DashboardCacheRefreshService>();

    // Response compression (gzip + brotli) — disabled in Development so dotnet-watch can inject the refresh script
    if (!builder.Environment.IsDevelopment())
    {
        builder.Services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
                new[] { "application/json", "image/svg+xml" });
        });
    }

    var app = builder.Build();

    // DashboardCacheRefreshService warms the optional dashboard cache in the
    // background. Database readiness must not wait for dashboard aggregation.

    // Configure QuestPDF license (Community is free for small teams)
    QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    // Configure the HTTP request pipeline
    app.UseMiddleware<ReadinessMiddleware>();
    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Error");
        app.UseHsts();
        app.UseHttpsRedirection();
    }

    // Enable response compression in non-development environments only (keeps dotnet-watch script injection working in Development)
    if (!app.Environment.IsDevelopment())
    {
        // Compression must come before static files so HTML gets compressed too
        app.UseResponseCompression();
    }

    // Static files with long browser cache (1 year) — CSS/JS/images/fonts
    // Employee photos are served through the session-protected photo controller.
    app.UseMiddleware<PrivateUploadAccessMiddleware>();

    var staticContentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
    staticContentTypes.Mappings[".avif"] = "image/avif";
    app.UseStaticFiles(new StaticFileOptions
    {
        ContentTypeProvider = staticContentTypes,
        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers.Append(
                "Cache-Control", "public,max-age=31536000,immutable");
        }
    });

    app.UseRouting();
    app.UseSession();
    app.UseMiddleware<RememberedLoginMiddleware>();
    app.UseRateLimiter();
    app.UseMiddleware<WebActivityFileAccessMiddleware>();
    
    // Add custom request logging middleware (after session, so we can access user info)
    app.UseRequestLogging();

    app.MapGet("/", context => 
    {
        context.Response.Redirect("/Dashboard");
        return Task.CompletedTask;
    });

    app.MapRazorPages();
    app.MapControllers();

    // Minimal API endpoint to return sections for a given department (used by client-side JS)
    app.MapGet("/api/sections", async (string deptId, OperatorCertificationRecord.Web.Services.SectionService sectionService) =>
    {
        if (string.IsNullOrWhiteSpace(deptId))
            return Results.Json(new List<object>());
        var sections = await sectionService.GetSectionsByDepartmentAsync(deptId);
        return Results.Json(sections);
    });

    app.MapGet("/api/processes", async (string workshopId, OperatorCertificationRecord.Web.Services.WorkshopService workshopService) =>
    {
        if (string.IsNullOrWhiteSpace(workshopId))
            return Results.Json(new List<object>());
        var processes = await workshopService.GetProcessesByWorkshopAsync(workshopId);
        return Results.Json(processes);
    });

    app.MapGet("/api/operatortrainings", async (OperatorCertificationRecord.Web.Services.OperatorTrainingService otService) =>
    {
        var list = await otService.GetAllOperatorTrainingAsync();
        return Results.Json(list);
    });

    Log.Information("Application started successfully. Listening on configured ports.");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly!");
    Environment.ExitCode = 1;
}
finally
{
    Log.Information("Application shutting down...");
    Log.CloseAndFlush();
}

