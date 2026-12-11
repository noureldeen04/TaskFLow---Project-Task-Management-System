using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models;
using TaskFlow_Project_Managment_System.Services;
using TaskFlow_Project_Managment_System.Hubs;

namespace TaskFlow_Project_Managment_System
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.AddControllersWithViews();
            builder.Services.AddAuthorization(options =>
            {
                // Secure by default: every endpoint requires an authenticated user
                // unless it explicitly opts out with [AllowAnonymous].
                options.FallbackPolicy = new AuthorizationPolicyBuilder()
                    .RequireAuthenticatedUser()
                    .Build();
            });
            builder.Services.AddMemoryCache();
            builder.Services.AddSignalR();
            var defaultConnection = builder.Configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");
            builder.Services.AddDbContext<WorkFlowContext>(options =>
                options.UseSqlServer(defaultConnection));

            var configuredKeyPath = builder.Configuration["DataProtection:KeysPath"];
            if (string.IsNullOrWhiteSpace(configuredKeyPath))
            {
                if (!builder.Environment.IsDevelopment())
                    throw new InvalidOperationException(
                        "Configure DataProtection:KeysPath with a persistent, writable directory for this environment.");

                configuredKeyPath = ".local/DataProtection-Keys";
            }

            var keyPath = Path.IsPathRooted(configuredKeyPath)
                ? configuredKeyPath
                : Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, configuredKeyPath));
            Directory.CreateDirectory(keyPath);
            var dataProtection = builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keyPath));
            if (OperatingSystem.IsWindows())
                dataProtection.ProtectKeysWithDpapi();

            builder.Services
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

            builder.Services.AddScoped<IPasswordHasher<User>, NonRehashingPasswordHasher>();

            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.Events.OnValidatePrincipal = SystemRoles.RefreshCookieRolesAsync;
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                options.SlidingExpiration = true;
            });

            builder.Services.AddSingleton<IValidateOptions<SmtpEmailOptions>, SmtpEmailOptionsValidator>();
            builder.Services.AddOptions<SmtpEmailOptions>()
                .BindConfiguration("Smtp")
                .ValidateOnStart();
            builder.Services.AddTransient<IAccountEmailSender, SmtpAccountEmailSender>();

            var otpSecret = builder.Configuration["Otp:HmacSecret"];
            var smtpPassword = builder.Configuration["Smtp:Password"];
            if (!string.IsNullOrWhiteSpace(otpSecret) &&
                string.Equals(otpSecret, smtpPassword, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Otp:HmacSecret must be a dedicated secret and must not reuse the SMTP password.");
            }

            builder.Services.AddSingleton<IValidateOptions<OtpOptions>, OtpOptionsValidator>();
            builder.Services.AddOptions<OtpOptions>()
                .BindConfiguration("Otp")
                .ValidateOnStart();
            builder.Services.AddSingleton<OtpRequestRateLimiter>();
            builder.Services.AddScoped<EmailOtpService>();
            builder.Services.AddScoped<PasswordRecoveryService>();
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<WorkspaceAccessService>();
            builder.Services.AddScoped<ActivityLogService>();
            builder.Services.AddScoped<NotificationService>();
            builder.Services.AddHostedService<DueDateReminderBackgroundService>();
            builder.Services.AddHostedService<NotificationDigestBackgroundService>();
            builder.Services.AddScoped<WorkspaceInvitationService>();
            builder.Services.AddScoped<ProjectBL>();
            builder.Services.AddScoped<KanbanBL>();
            builder.Services.AddScoped<TaskBL>();
            builder.Services.AddScoped<TimeTrackingBL>();
            builder.Services.AddScoped<TaskDiscussion>();
            builder.Services.AddSingleton<DiscussionContent>();
            builder.Services.AddSingleton<AttachmentStorage>();
            builder.Services.AddHostedService<AttachmentCleanup>();
            builder.Services.AddScoped<DashboardBL>();
            builder.Services.AddScoped<GanttBL>();
            builder.Services.AddSingleton<BoardPresenceTracker>();
            var app = builder.Build();


            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
            }

            app.UseRouting();
            app.UseStaticFiles();

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapStaticAssets().AllowAnonymous();

            app.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}")
                .WithStaticAssets();
            app.MapHub<NotificationHub>("/notificationHub").RequireAuthorization();

            await SystemRoles.InitializeAsync(app.Services.GetRequiredService<IServiceScopeFactory>());
            await app.RunAsync();
        }
    }
}
