using Microsoft.AspNetCore.Authorization;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow_Project_Managment_System.Extensions
{
    /// <summary>
    /// Service registrations for the TaskFlow web app, grouped by area.
    /// Program.cs calls <see cref="AddTaskFlowServices"/>, which runs each group in order.
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        // Secure cookies cannot survive an HTTP login or recovery redirect.
        public static void UseAccountHttps(this IApplicationBuilder app)
        {
            app.UseWhen(context => context.Request.Path.StartsWithSegments("/Account"),
                branch => branch.UseHttpsRedirection());
        }

        public static IServiceCollection AddTaskFlowServices(this IServiceCollection services,
            IConfiguration configuration, IWebHostEnvironment environment)
        {
            services.AddWebServices();
            services.AddDatabase(configuration);
            services.AddPersistentDataProtection(configuration, environment);
            services.AddIdentityServices(environment);
            services.AddEmailServices();
            services.AddOtpServices(configuration);
            services.AddApplicationServices();
            services.AddBackgroundServices();
            return services;
        }

        /// <summary>MVC, the secure-by-default authorization policy, caching and SignalR.</summary>
        public static IServiceCollection AddWebServices(this IServiceCollection services)
        {
            services.AddHttpsRedirection(options => options.HttpsPort = 443);
            services.AddControllersWithViews();
            services.AddAuthorization(options =>
            {
                // Secure by default: every endpoint requires an authenticated user
                // unless it explicitly opts out with [AllowAnonymous].
                options.FallbackPolicy = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .Build();
            });
            services.AddMemoryCache();
            services.AddSignalR();
            return services;
        }

        public static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
        {
            var defaultConnection = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

            services.AddDbContext<WorkFlowContext>(options => options.UseSqlServer(defaultConnection));

            return services;
        }

        /// <summary>Stores data-protection keys on disk so cookies and tokens survive restarts.</summary>
        public static IServiceCollection AddPersistentDataProtection(this IServiceCollection services,
            IConfiguration configuration, IWebHostEnvironment environment)
        {
            var configuredKeyPath = configuration["DataProtection:KeysPath"];
            if (string.IsNullOrWhiteSpace(configuredKeyPath))
            {
                if (!environment.IsDevelopment())
                    throw new InvalidOperationException(
                        "Configure DataProtection:KeysPath with a persistent, writable directory for this environment.");

                configuredKeyPath = ".local/DataProtection-Keys";
            }

            var keyPath = Path.IsPathRooted(configuredKeyPath)
                ? configuredKeyPath
                : Path.GetFullPath(Path.Combine(environment.ContentRootPath, configuredKeyPath));
            Directory.CreateDirectory(keyPath);
            var dataProtection = services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
            // Shared IIS pools may lack a user profile. Keep the PFX outside the site
            // and its password in the host's environment, separate from the key ring.
            var certificatePassword = configuration["DataProtection:CertificatePassword"];
            var certificatePath = Path.Combine(keyPath, "..", "certs", "taskflow.pfx");
            if (!string.IsNullOrEmpty(certificatePassword) || File.Exists(certificatePath))
            {
                if (string.IsNullOrWhiteSpace(certificatePassword) || !File.Exists(certificatePath))
                    throw new InvalidOperationException("Data Protection requires both taskflow.pfx and DataProtection:CertificatePassword.");

                var certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath, certificatePassword,
                    X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
                if (!certificate.HasPrivateKey || certificate.GetRSAPublicKey() is null)
                    throw new InvalidOperationException("The Data Protection certificate requires an RSA private key.");
                dataProtection.ProtectKeysWithCertificate(certificate);
            }
            else if (OperatingSystem.IsWindows() && configuration.GetValue("DataProtection:UseDpapi", true))
                dataProtection.ProtectKeysWithDpapi();
            return services;
        }

        /// <summary>ASP.NET Core Identity, the password hasher and the sign-in cookie.</summary>
        public static IServiceCollection AddIdentityServices(this IServiceCollection services,
            IWebHostEnvironment environment)
        {
            services
                .AddIdentity<User, IdentityRole<int>>(options =>
                {
                    options.User.RequireUniqueEmail = true;
                    options.User.AllowedUserNameCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._@+!#$%&'*%/=?^_`{|}~";
                    options.SignIn.RequireConfirmedEmail = true;
                    options.Password.RequiredLength = 8;
                    options.Password.RequireDigit = true;
                    options.Password.RequireLowercase = true;
                    options.Password.RequireUppercase = true;
                    options.Password.RequireNonAlphanumeric = true;
                    options.Lockout.MaxFailedAccessAttempts = 5;
                    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
                })
                .AddEntityFrameworkStores<WorkFlowContext>()
                .AddDefaultTokenProviders();

            services.AddScoped<IPasswordHasher<User>, NonRehashingPasswordHasher>();

            services.ConfigureApplicationCookie(options =>
            {
                options.Events.OnValidatePrincipal = SystemRoles.RefreshCookieRolesAsync;
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                options.SlidingExpiration = true;
            });
            return services;
        }

        /// <summary>SMTP settings (validated when sending) and the account email sender.</summary>
        public static IServiceCollection AddEmailServices(this IServiceCollection services)
        {
            services.AddOptions<SmtpEmailOptions>().BindConfiguration("SmtpSettings");
            services.AddTransient<IAccountEmailSender, SmtpAccountEmailSender>();
            return services;
        }

        /// <summary>One-time-code sign-in and password recovery.</summary>
        public static IServiceCollection AddOtpServices(this IServiceCollection services, IConfiguration configuration)
        {
            var otpSecret = configuration["Otp:HmacSecret"];
            var smtpPassword = configuration["SmtpSettings:Password"];
            if (!string.IsNullOrWhiteSpace(otpSecret) &&
                string.Equals(otpSecret, smtpPassword, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Otp:HmacSecret must be a dedicated secret and must not reuse the SMTP password.");
            }

            services.AddSingleton<IValidateOptions<OtpOptions>, OtpOptionsValidator>();
            services.AddOptions<OtpOptions>()
                .BindConfiguration("Otp")
                .ValidateOnStart();
            services.AddSingleton<OtpRequestRateLimiter>();
            services.AddScoped<EmailOtpService>();
            services.AddScoped<PasswordRecoveryService>();
            return services;
        }

        /// <summary>Workspace, project, task, discussion, attachment and notification services.</summary>
        public static IServiceCollection AddApplicationServices(this IServiceCollection services)
        {
            services.AddHttpContextAccessor();
            services.AddScoped<WorkspaceAccessService>();
            services.AddScoped<ProjectSelectionService>();
            services.AddScoped<ActivityLogService>();
            services.AddScoped<NotificationService>();
            services.AddScoped<WorkspaceInvitationService>();
            services.AddScoped<ProjectBL>();
            services.AddScoped<KanbanBL>();
            services.AddScoped<TaskBL>();
            services.AddScoped<TimeTrackingBL>();
            services.AddScoped<AccountDeletionService>();
            services.AddScoped<SystemSettingsService>();
            services.AddScoped<SubscriptionService>();
            services.AddScoped<AdminDataExportService>();
            services.AddScoped<AdminPanelService>();
            services.AddScoped<TaskDiscussion>();
            services.AddSingleton<DiscussionContent>();
            services.AddSingleton<AttachmentStorage>();
            services.AddScoped<DashboardBL>();
            services.AddScoped<GanttBL>();
            services.AddSingleton<BoardPresenceTracker>();
            return services;
        }

        /// <summary>Hosted services that run on a timer: reminders, notification digests and attachment cleanup.</summary>
        public static IServiceCollection AddBackgroundServices(this IServiceCollection services)
        {
            services.AddHostedService<DueDateReminderBackgroundService>();
            services.AddHostedService<NotificationDigestBackgroundService>();
            services.AddHostedService<AttachmentCleanup>();
            return services;
        }
    }
}
