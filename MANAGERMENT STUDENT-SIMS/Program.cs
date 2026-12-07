using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using MANAGERMENT_STUDENT_SIMS.Data;
using MANAGERMENT_STUDENT_SIMS.Contexts;
using MANAGERMENT_STUDENT_SIMS.Repositories;
using MANAGERMENT_STUDENT_SIMS.Services;
using Microsoft.AspNetCore.Mvc.Razor;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = Path.Combine("Frontend", "wwwroot")
});

var keyDirectory = Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys"));
// Each copy of the project has its own key ring, so give its cookies a per-folder suffix.
// Otherwise two copies on one machine (same localhost port) try to decrypt each other's cookies.
var cookieSuffix = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes(builder.Environment.ContentRootPath.ToUpperInvariant())))[..8].ToLowerInvariant();
builder.Services.AddAntiforgery(options => options.Cookie.Name = $"SIMS.Antiforgery.{cookieSuffix}");

builder.Services.AddControllersWithViews();

// REST API (/api/v1/...): JWT settings and the Swagger document. See Backend/Api/ApiInfrastructure.cs for the conventions.
var jwtOptions = MANAGERMENT_STUDENT_SIMS.Api.JwtTokenService.Load(builder.Configuration, out var jwtKeyGenerated);
builder.Services.AddSingleton(jwtOptions);
builder.Services.AddSingleton<MANAGERMENT_STUDENT_SIMS.Api.JwtTokenService>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(MANAGERMENT_STUDENT_SIMS.Api.ApiSwagger.Configure);
builder.Services.Configure<RazorViewEngineOptions>(options =>
{
    options.ViewLocationFormats.Clear();
    options.ViewLocationFormats.Add("/Frontend/Views/{1}/{0}.cshtml");
    options.ViewLocationFormats.Add("/Frontend/Views/Shared/{0}.cshtml");
    options.AreaViewLocationFormats.Clear();
    options.AreaViewLocationFormats.Add("/Frontend/Areas/{2}/Views/{1}/{0}.cshtml");
    options.AreaViewLocationFormats.Add("/Frontend/Areas/{2}/Views/Shared/{0}.cshtml");
    options.AreaViewLocationFormats.Add("/Frontend/Views/Shared/{0}.cshtml");
});
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(keyDirectory)
    .SetApplicationName("SIMS");
var authentication = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.Name = $"SIMS.Auth.{cookieSuffix}";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // API callers get a status code, not the HTML login page / access-denied redirect.
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = StatusCodes.Status403Forbidden;
            else context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
    })
    .AddJwtBearer(Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerDefaults.AuthenticationScheme, options =>
    {
        options.MapInboundClaims = false; // keep the exact claim types the token was issued with
        options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true, ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = MANAGERMENT_STUDENT_SIMS.Api.JwtTokenService.SigningKey(jwtOptions),
            ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = System.Security.Claims.ClaimTypes.Name,
            RoleClaimType = System.Security.Claims.ClaimTypes.Role
        };
        // A token stays signed until it expires, so re-check the account on every call:
        // a locked, disabled or deleted account (or a changed role) stops working immediately.
        options.Events = new Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var username = context.Principal?.FindFirst("username")?.Value;
                var role = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
                var user = string.IsNullOrWhiteSpace(username) ? null
                    : await context.HttpContext.RequestServices.GetRequiredService<IUserRepository>().FindByUsernameAsync(username, context.HttpContext.RequestAborted);
                if (user is null || user.Status != MANAGERMENT_STUDENT_SIMS.Models.AccountStatus.Active || user.Role != role)
                    context.Fail("The account is no longer active or its role changed. Sign in again.");
            }
        };
    })
    // Short-lived cookie that only holds Google's answer until AccountController matches it to a SIMS account.
    .AddCookie(MANAGERMENT_STUDENT_SIMS.Controllers.AccountController.ExternalScheme, options =>
    {
        options.Cookie.Name = $"SIMS.External.{cookieSuffix}";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
    });
// Google sign-in is enabled only when ClientId/ClientSecret are set (user-secrets: Authentication:Google:ClientId / ClientSecret).
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    authentication.AddGoogle(options =>
    {
        options.ClientId = googleClientId;
        options.ClientSecret = googleClientSecret;
        options.SignInScheme = MANAGERMENT_STUDENT_SIMS.Controllers.AccountController.ExternalScheme;
        options.CallbackPath = "/signin-google";
        options.Scope.Add("email");
        options.BackchannelTimeout = TimeSpan.FromSeconds(30);
        // Google can fail after the user picks an account (network reset, user pressed Cancel, expired state).
        // Send the user back to the login page with a message instead of showing the error page.
        options.Events.OnRemoteFailure = context =>
        {
            var tempData = context.HttpContext.RequestServices
                .GetRequiredService<Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataDictionaryFactory>()
                .GetTempData(context.HttpContext);
            tempData["LoginError"] = context.Failure is HttpRequestException or IOException || context.Failure?.InnerException is HttpRequestException or IOException
                ? "Could not connect to Google. Check the Internet connection and try again."
                : "Google sign-in was cancelled or did not finish. Please try again.";
            tempData.Save();
            context.Response.Redirect("/Account/Login");
            context.HandleResponse();
            return Task.CompletedTask;
        };
    });
}
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("Reports.View", policy => policy.RequireRole("Admin", "Teacher"));
    options.AddPolicy("Reports.Export", policy => policy.RequireRole("Admin"));
});

builder.Services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
// SQL Server (SimsDb, ConnectionStrings:SimsDb): accounts, permissions, password resets, tuition payments,
// fee charges, online payment orders and the audit log. Academic data below stays in App_Data CSV files.
builder.Services.AddSingleton<MANAGERMENT_STUDENT_SIMS.Data.SqlDatabase>();
builder.Services.AddSingleton<MANAGERMENT_STUDENT_SIMS.Data.SqlDatabaseInitializer>();
builder.Services.AddSingleton<IUserRepository, SqlUserRepository>();
builder.Services.AddSingleton<IAuditLogRepository, SqlAuditLogRepository>();
builder.Services.AddSingleton<IRoleContext, SqlRoleContext>();
builder.Services.AddSingleton<IPermissionContext, SqlPermissionContext>();
builder.Services.AddSingleton<IPasswordResetContext, SqlPasswordResetContext>();
builder.Services.AddSingleton<IPaymentContext, SqlPaymentContext>();
builder.Services.AddSingleton<IFeeChargeContext, SqlFeeChargeContext>();
builder.Services.AddSingleton<IPaymentOrderContext, SqlPaymentOrderContext>();
builder.Services.AddSingleton<StudentContextCsv>();
builder.Services.AddSingleton<IStudentContext>(provider => provider.GetRequiredService<StudentContextCsv>());
builder.Services.AddSingleton<CourseContextCsv>();
builder.Services.AddSingleton<ICourseContext>(provider => provider.GetRequiredService<CourseContextCsv>());
builder.Services.AddSingleton<EnrollmentContextCsv>();
builder.Services.AddSingleton<IEnrollmentContext>(provider => provider.GetRequiredService<EnrollmentContextCsv>());
builder.Services.AddSingleton<GradeContextCsv>();
builder.Services.AddSingleton<IGradeContext>(provider => provider.GetRequiredService<GradeContextCsv>());
builder.Services.AddSingleton<ClassSectionContextCsv>();
builder.Services.AddSingleton<IClassSectionContext>(provider => provider.GetRequiredService<ClassSectionContextCsv>());
builder.Services.AddSingleton<FacultyContextCsv>();
builder.Services.AddSingleton<IFacultyContext>(provider => provider.GetRequiredService<FacultyContextCsv>());
builder.Services.AddSingleton<AttendanceContextCsv>();
builder.Services.AddSingleton<IAttendanceSessionContext, AttendanceSessionContextCsv>();
builder.Services.AddSingleton<AttendanceService>();
builder.Services.AddSingleton<ICourseMaterialContext, CourseMaterialContextCsv>();
builder.Services.AddSingleton<CourseMaterialService>();
builder.Services.AddSingleton<IAssignmentContext, AssignmentContextCsv>();
builder.Services.AddSingleton<ISubmissionContext, SubmissionContextCsv>();
builder.Services.AddSingleton<AssignmentGradeSync>();
builder.Services.AddSingleton<AssignmentService>();
// Real SMTP when Smtp:Host and Smtp:Username are set (values from user-secrets); otherwise e-mails are only logged.
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
if (builder.Configuration.GetSection("Smtp").Get<SmtpOptions>() is { IsConfigured: true })
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
else
    builder.Services.AddSingleton<IEmailSender, LogEmailSender>();
builder.Services.AddScoped<PasswordResetService>();
// VNPay: TmnCode/HashSecret come from appsettings.Development.json or user-secrets, never from source code.
builder.Services.Configure<VnPayOptions>(builder.Configuration.GetSection("VnPay"));
builder.Services.AddSingleton<VnPayService>();
builder.Services.AddScoped<OnlinePaymentService>();
builder.Services.Configure<BankTransferOptions>(builder.Configuration.GetSection("BankTransfer"));
builder.Services.AddSingleton<BankTransferService>();
builder.Services.AddSingleton<TuitionService>();
builder.Services.AddSingleton<ISemesterContext, SemesterContextCsv>();
builder.Services.AddSingleton<IMajorContext, MajorContextCsv>();
builder.Services.AddSingleton<ICurriculumContext, CurriculumContextCsv>();
builder.Services.AddSingleton<RegistrationPeriodContextCsv>();
builder.Services.AddSingleton<IRegistrationPeriodContext>(provider => provider.GetRequiredService<RegistrationPeriodContextCsv>());
builder.Services.AddSingleton<INotificationContext, NotificationContextCsv>();
builder.Services.AddScoped<PermissionService>();

builder.Services.AddScoped<IAccountAuthenticationService, AuthenticationService>();
builder.Services.AddScoped<StudentService>();
builder.Services.AddScoped<FacultyService>();
builder.Services.AddScoped<CourseService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<EnrollmentService>();
builder.Services.AddScoped<ClassSectionService>();
builder.Services.AddScoped<SemesterService>();
builder.Services.AddScoped<MajorService>();
builder.Services.AddScoped<GlobalSearchService>();
builder.Services.AddScoped<GradeService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ClassReportService>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddSingleton<IMenuService, MenuService>();
builder.Services.AddSingleton<IRegistrationRule, PrerequisiteRule>();
builder.Services.AddSingleton<IRegistrationRule, CreditLimitRule>();
builder.Services.AddSingleton<IRegistrationRule, ScheduleConflictRule>();
builder.Services.AddSingleton<IRegistrationRule, CapacityRule>();
builder.Services.AddSingleton<IRegistrationRule, RegistrationPeriodRule>();
builder.Services.AddSingleton<IGradeCalculator, WeightedGradeCalculator>();
builder.Services.AddSingleton<CsvDataSeeder>();
builder.Services.AddSingleton<MANAGERMENT_STUDENT_SIMS.Data.DemoAccountSeeder>();

var app = builder.Build();

// Behind a proxy such as GitHub Codespaces the public https address comes in X-Forwarded-* headers;
// Google sign-in needs it to build the right redirect address.
if (app.Configuration.GetValue<bool>("ForwardedHeaders:Enabled"))
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
            | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
            | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost
    };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}
if (jwtKeyGenerated)
    app.Logger.LogWarning("Jwt:Key is not configured; API tokens use a temporary key and stop working after a restart. " +
        "Set it with: dotnet user-secrets set \"Jwt:Key\" \"<at least 32 random characters>\"");

// Swagger UI only in Development: /swagger lists every /api/v1 endpoint and lets you try them with a Bearer token.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/swagger/v1/swagger.json", "SIMS API v1"));
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Account}/{action=Login}/{id?}")
    .WithStaticAssets();

// Creates SimsDb (tables + initial data) on first run and does nothing after that.
await app.Services.GetRequiredService<MANAGERMENT_STUDENT_SIMS.Data.SqlDatabaseInitializer>().InitializeAsync();
await app.Services.GetRequiredService<CsvDataSeeder>().SeedAsync();
await app.Services.GetRequiredService<MANAGERMENT_STUDENT_SIMS.Data.DemoAccountSeeder>().SeedAsync();
await app.Services.GetRequiredService<IRoleContext>().SeedIfMissing();
await app.Services.GetRequiredService<IPermissionContext>().SeedIfMissing();
await app.Services.GetRequiredService<INotificationContext>().SeedIfMissing();

app.Run();
