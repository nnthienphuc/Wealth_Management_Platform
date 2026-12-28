using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PersonalPortfolioTracker.Data;
using PersonalPortfolioTracker.Data.Repositories;
using PersonalPortfolioTracker.Services.AccountService;
using PersonalPortfolioTracker.Services.AuthService;
using PersonalPortfolioTracker.Services.DashboardService;
using PersonalPortfolioTracker.Services.EmailService;
using PersonalPortfolioTracker.Services.HoldingService;
using PersonalPortfolioTracker.Services.TickerService;
using PersonalPortfolioTracker.Services.TickerTypeService;
using PersonalPortfolioTracker.Services.TransactionService;
using PersonalPortfolioTracker.Services.UploadImageService;
using PersonalPortfolioTrackerAPI.Middlewares;
using System.Text;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    EnvironmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"
});

// Đọc biến môi trường
builder.Configuration
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables();

var jwtKey = Environment.GetEnvironmentVariable("JWT_SECRET_KEY") ?? builder.Configuration["Jwt:Key"];

//Console.WriteLine($"[DEBUG] JWT Key: {jwtKey}");
//Console.WriteLine($"[DEBUG] JWT Key Length: {jwtKey.Length}");

// Kết nối DB
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

if (string.IsNullOrEmpty(connectionString))
{
    throw new InvalidOperationException("Connection string 'DefaultConnection' is missing or null! Please check appsettings or Render Environment Variables.");
}

builder.Services.AddDbContext<PortfolioTrackerContext>(options =>
{
    options.UseSqlServer(connectionString);
    // Chỉ hiển thị tham số SQL (thay thế dấu ?) khi ở môi trường Development
    if (builder.Environment.IsDevelopment())
        options.EnableSensitiveDataLogging();
});

// Ẩn để test chạy web trên điện thoại, test oke thì bật lại và set hard url lại
//builder.Services.AddCors(options =>
//{
//    options.AddPolicy("AllowFrontend", policy =>
//        policy
//            .WithOrigins("http://localhost:5176")
//            .AllowAnyHeader()
//            .AllowAnyMethod()
//            .AllowCredentials());
//});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
        policy
            .AllowAnyOrigin()
            .AllowAnyHeader()
            .AllowAnyMethod());
});

// JWT Authentication
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var principal = context.Principal;
                if (!Guid.TryParse(principal?.FindFirst("investorId")?.Value, out var investorId) ||
                    !Guid.TryParse(principal?.FindFirst("wmp_auth_revision")?.Value, out var revision))
                {
                    context.Fail("A current Google sign-in is required.");
                    return;
                }

                var contextDb = context.HttpContext.RequestServices.GetRequiredService<PortfolioTrackerContext>();
                var account = await contextDb.Investors.AsNoTracking()
                    .Where(i => i.ID == investorId && i.IsActivated && i.GoogleSubject != null)
                    .Select(i => new { i.MfaRevision, MfaEnabled = i.MfaLastStep != null, i.IsAdmin, i.Email, i.GoogleSubject })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
                if (account == null || (account.MfaRevision ?? Guid.Empty) != revision ||
                    (account.MfaEnabled && principal?.HasClaim("wmp_mfa", "totp") != true) ||
                    (principal?.IsInRole("Admin") == true &&
                     !AuthService.IsOwnerAdmin(account.IsAdmin, account.Email, account.GoogleSubject)))
                    context.Fail("This session is no longer valid. Sign in again.");
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
    });

// Swagger (Dev only)
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v2", new OpenApiInfo { Title = "Personal Portfolio Tracker API", Version = "v2" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = @"JWT Authorization header using the Bearer scheme. Example: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
                In = ParameterLocation.Header
            },
            new List<string>()
        }
    });
});

//Console.WriteLine(">>>> Using ConnectionString: " + connectionString);

// Services & DI
builder.Services.AddHttpContextAccessor(); // để inject được IHttpContextAccessor
builder.Services.AddHttpClient<EmailSenderService>(client =>
{
    client.BaseAddress = new Uri("https://api.resend.com/");
    client.Timeout = TimeSpan.FromSeconds(10);
})
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RedactLoggedHeaders(new[] { "Authorization" });
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ITickerTypeService, TickerTypeService>();
builder.Services.AddScoped<ITickerService, TickerService>();
builder.Services.AddHostedService<TickerPriceUpdateWorker>();
builder.Services.AddScoped<IAccountService, AccountService>();
builder.Services.AddScoped<IHoldingService, HoldingService>();
builder.Services.AddScoped<ITransactionService, TransactionService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IUploadImageService, UploadImageService>();
// Add cac builder.Services.AddScoped o day

// Controllers
builder.Services.AddControllersWithViews();

var app = builder.Build();

// Swagger UI
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v2/swagger.json", "Personal Portfolio Tracker API V2");
    c.RoutePrefix = "swagger";
});


app.UseHttpsRedirection();

var storageSetting = builder.Configuration["Storage:RootPath"] ?? "Storage";
string storageRoot;

bool isRunningInDocker = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true";

if (isRunningInDocker)
{
    storageRoot = Path.Combine("/app", storageSetting);
}
else
{
    storageRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, storageSetting));
}

Directory.CreateDirectory(storageRoot);
var tickerNotesPath = Path.Combine(storageRoot, "TickerNotes");
Directory.CreateDirectory(tickerNotesPath);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(tickerNotesPath),
    RequestPath = "/TickerNotes"
});

app.UseMiddleware<ExceptionMiddleware>();

app.UseRouting();

app.UseCors("AllowFrontend");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
