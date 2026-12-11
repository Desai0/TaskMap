using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using TaskMap.Web.Data;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Hubs;
using TaskMap.Web.Security;
using TaskMap.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// Data Protection (persist keys outside ephemeral storage unless disabled in tests)
if (!builder.Configuration.GetValue<bool>("Testing:DisablePersistentKeys"))
{
    var keysDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys");
    Directory.CreateDirectory(keysDirectory);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
        .SetApplicationName("TaskMap");
}

// EF Core (SQLite)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=taskmap.db";

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

// ASP.NET Core Identity
builder.Services
    .AddIdentity<AppUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 6;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;

        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Lockout.AllowedForNewUsers = true;

        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;

    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

// Dual Auth: Identity Cookie (default for Razor Pages) + JWT Bearer (for /api & SignalR)
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? new JwtOptions();

if (Encoding.UTF8.GetByteCount(jwtOptions.SecretKey) < 32)
{
    throw new InvalidOperationException("Configuration 'Jwt:SecretKey' must be at least 32 bytes long.");
}

var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SecretKey));

builder.Services.AddAuthentication()
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;

                if (!string.IsNullOrEmpty(accessToken)
                    && path.StartsWithSegments("/hubs/project-board", StringComparison.OrdinalIgnoreCase))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

// Authorization policies & resource-based handlers
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(
        TaskPolicies.CanEditTask,
        policy => policy.Requirements.Add(new TaskOperationRequirement(TaskPolicies.CanEditTask)));

    options.AddPolicy(
        TaskPolicies.CanDeleteTask,
        policy => policy.Requirements.Add(new TaskOperationRequirement(TaskPolicies.CanDeleteTask)));

    options.AddPolicy(
        TaskPolicies.CanChangeTaskStatus,
        policy => policy.Requirements.Add(new TaskOperationRequirement(TaskPolicies.CanChangeTaskStatus)));

    options.AddPolicy(
        TaskPolicies.CanDeleteComment,
        policy => policy.Requirements.Add(new CommentOperationRequirement(TaskPolicies.CanDeleteComment)));
});

builder.Services.AddSingleton<IAuthorizationHandler, TaskAuthorizationHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, CommentAuthorizationHandler>();
builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();

// Antiforgery for Razor Pages forms and AJAX endpoints
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

builder.Services.AddRazorPages()
    .AddMvcOptions(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));

builder.Services.AddControllers();

// SignalR & Domain services
builder.Services.AddSignalR();
builder.Services.AddSingleton<IOnlinePresenceTracker, OnlinePresenceTracker>();
builder.Services.AddScoped<ITaskRealtimeNotifier, TaskRealtimeNotifier>();
builder.Services.AddScoped<TaskService>();

// OpenAPI / Swagger (v1 & v2)
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "TaskMap API v1",
        Version = "v1",
        Description = "REST API v1 for TaskMap projects, tasks, labels, comments, and JWT authentication."
    });

    options.SwaggerDoc("v2", new OpenApiInfo
    {
        Title = "TaskMap API v2",
        Version = "v2",
        Description = "REST API v2 for TaskMap enriched task views, roadmap timelines, and analytics."
    });

    options.DocInclusionPredicate((docName, apiDesc) =>
    {
        if (!string.IsNullOrEmpty(apiDesc.GroupName))
        {
            return string.Equals(apiDesc.GroupName, docName, StringComparison.OrdinalIgnoreCase);
        }

        var relativePath = apiDesc.RelativePath ?? string.Empty;
        if (relativePath.StartsWith("api/v2/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(docName, "v2", StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(docName, "v1", StringComparison.OrdinalIgnoreCase);
    });

    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }

    var bearerScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter JWT Bearer token",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Reference = new OpenApiReference
        {
            Type = ReferenceType.SecurityScheme,
            Id = JwtBearerDefaults.AuthenticationScheme
        }
    };

    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, bearerScheme);
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { bearerScheme, Array.Empty<string>() }
    });
});

var app = builder.Build();

// Apply migrations & idempotent seed on startup (skipped during EF design-time tools or explicit test opt-out)
if (!EF.IsDesignTime && !app.Configuration.GetValue<bool>("SkipDbInitialization"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(scope.ServiceProvider);
}

// Middleware pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "TaskMap API v1");
    options.SwaggerEndpoint("/swagger/v2/swagger.json", "TaskMap API v2");
    options.RoutePrefix = "swagger";
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.MapControllers();
app.MapHub<ProjectBoardHub>("/hubs/project-board");

app.Run();

public partial class Program { }
