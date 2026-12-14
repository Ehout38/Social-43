using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<Store>(o => o.UseSqlite("Data Source=app.db"));
builder.Services.AddIdentity<Member, IdentityRole>(o =>
{
    o.User.RequireUniqueEmail = true;
    o.SignIn.RequireConfirmedEmail = true;
}).AddEntityFrameworkStores<Store>().AddDefaultTokenProviders();
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero);
builder.Services.ConfigureApplicationCookie(o => o.LoginPath = "/Home/Login");
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    services.GetRequiredService<Store>().Database.EnsureCreated();
    var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (var name in new[] { "Admin", "Moderator", "User" })
        if (!await roles.RoleExistsAsync(name))
            await roles.CreateAsync(new IdentityRole(name));

    var users = services.GetRequiredService<UserManager<Member>>();
    var password = builder.Configuration["ADMIN_PASSWORD"];
    if (!string.IsNullOrEmpty(password) && await users.FindByNameAsync("admin") == null)
    {
        var admin = new Member { UserName = "admin", Email = "admin@example.test", EmailConfirmed = true };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded || !(await users.AddToRoleAsync(admin, "Admin")).Succeeded)
            throw new InvalidOperationException("Check the admin password and account settings.");
    }

}
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("home", "{controller=Home}/{action=Index}/{id?}");
app.Run();

public class Member : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public string Bio { get; set; } = "";
}

public class Entry
{
    public int Id { get; set; }
    public Member Author { get; set; } = null!;
    public string AuthorId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime Published { get; set; } = DateTime.UtcNow;
    public string Audience { get; set; } = "Public";
    public bool Hidden { get; set; }
}

public class Store(DbContextOptions<Store> options) : IdentityDbContext<Member>(options)
{
    public DbSet<Entry> Entries => Set<Entry>();
    public DbSet<Connection> Links => Set<Connection>();
}

[Authorize]
public class HomeController(Store db, UserManager<Member> users, SignInManager<Member> auth) : Controller
{
    string Me => users.GetUserId(User)!;

    IActionResult Go(string page = "Index", string? message = null)
    {
        TempData["Message"] = message;
        return RedirectToAction(page);
    }

    IActionResult Error(IdentityResult result, string page)
    {
        return Go(page, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    [AllowAnonymous, HttpGet]
    public IActionResult Login() => View();

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Login(string login, string password)
    {
        if (!ModelState.IsValid) return Go("Login", "Enter your login and password.");
        var result = await auth.PasswordSignInAsync(login, password, false, true);
        if (result.Succeeded) return Go();
        return Go("Login", result.IsNotAllowed ? "Confirm your email first." :
            result.IsLockedOut ? "Account locked." : "Invalid login or password.");
    }

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Register(string login, [EmailAddress] string email, string password)
    {
        if (!ModelState.IsValid) return Go("Login", "Complete all fields with valid data.");
        if (login.Equals("admin", StringComparison.OrdinalIgnoreCase) || email.Equals("admin@example.test", StringComparison.OrdinalIgnoreCase))
            return Go("Login", "Reserved account.");
        var member = new Member { UserName = login, Email = email, DisplayName = login };
        var result = await users.CreateAsync(member, password);
        if (!result.Succeeded) return Error(result, "Login");
        var assigned = await users.AddToRoleAsync(member, "User");
        if (!assigned.Succeeded) return Error(assigned, "Login");
        var token = await users.GenerateEmailConfirmationTokenAsync(member);
        var link = Url.Action("Confirm", "Home", new { id = member.Id, token }, Request.Scheme);
        Console.WriteLine($"Confirm email: {link}");
        return Go("Login", "Open the confirmation link printed in the server console.");

    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await auth.SignOutAsync();
        return Go("Login");
    }

    [AllowAnonymous]
    public async Task<IActionResult> Confirm(string id, string token)
    {
        var account = await users.FindByIdAsync(id);
        if (account == null || !ModelState.IsValid) return BadRequest();
        var result = await users.ConfirmEmailAsync(account, token);
        return Go("Login", result.Succeeded ? "Email confirmed." : "Invalid confirmation link.");
    }

    IQueryable<Connection> MyLinks => db.Links.Where(x => x.Sender == Me || x.Receiver == Me);

    [AllowAnonymous]
    public async Task<IActionResult> Index()
    {
        var friends = MyLinks.Where(x => x.Accepted).Select(x => x.Sender == Me ? x.Receiver : x.Sender);
        return View(await db.Entries.Include(x => x.Author)
            .Where(x => !x.Hidden && (x.Audience == "Public" || x.AuthorId == Me ||
                (x.Audience == "Friends" && friends.Contains(x.AuthorId))))
            .OrderByDescending(x => x.Published).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Publish(string description, string audience)
    {
        if (!ModelState.IsValid || audience is not ("Public" or "Private" or "Friends"))
            return Go("Index", "Choose a valid audience and write a post.");
        db.Entries.Add(new Entry { AuthorId = Me, Description = description, Audience = audience });
        await db.SaveChangesAsync();
        return Go();
    }

    [HttpPost, Authorize(Roles = "Moderator")]
    public async Task<IActionResult> Moderate(int id, string? description, bool hide)
    {
        var post = await db.Entries.SingleOrDefaultAsync(x =>
            x.Id == id && x.AuthorId != Me && x.Audience == "Public" && !x.Hidden);
        if (post == null) return NotFound();
        if (hide) post.Hidden = true;
        else if (!string.IsNullOrWhiteSpace(description)) post.Description = description;
        else return BadRequest();
        await db.SaveChangesAsync();
        return Go();
    }

    public async Task<IActionResult> Friends()
    {
        ViewBag.Links = await MyLinks.ToListAsync();
        ViewBag.Me = Me;
        return View(await users.Users.Where(x => x.Id != Me && x.EmailConfirmed).OrderBy(x => x.UserName).ToListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Invite(string id)
    {
        if (id == Me || !await users.Users.AnyAsync(x => x.Id == id && x.EmailConfirmed)) return BadRequest();
        var key = string.CompareOrdinal(Me, id) < 0 ? Me + ":" + id : id + ":" + Me;
        if (await db.Links.FindAsync(key) == null)
        {
            db.Links.Add(new Connection { Id = key, Sender = Me, Receiver = id });
            await db.SaveChangesAsync();
        }
        return Go("Friends");
    }

    [HttpPost]
    public async Task<IActionResult> Respond(string id, bool accept)
    {
        var request = await db.Links.SingleOrDefaultAsync(x => x.Sender == id && x.Receiver == Me && !x.Accepted);
        if (request == null) return NotFound();
        if (accept) request.Accepted = true;
        else db.Remove(request);
        await db.SaveChangesAsync();
        return Go("Friends");
    }

    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Admin()
    {
        var accounts = await users.Users.OrderBy(x => x.UserName).ToListAsync();
        var roles = new Dictionary<string, string>();
        foreach (var account in accounts)
            roles[account.Id] = (await users.GetRolesAsync(account)).SingleOrDefault() ?? "User";
        ViewBag.Roles = roles;
        ViewBag.Me = Me;
        return View(accounts);
    }

    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Manage(string id, string? role, bool? block)
    {
        var account = await users.FindByIdAsync(id);
        if (account == null || id == Me) return BadRequest();
        await using var transaction = await db.Database.BeginTransactionAsync();
        IdentityResult result;
        if (block.HasValue)
            result = await users.SetLockoutEndDateAsync(account, block.Value ? DateTimeOffset.MaxValue : null);
        else
        {
            if (role is not ("User" or "Moderator" or "Admin")) return BadRequest();
            var current = await users.GetRolesAsync(account);
            if (current.Contains(role)) return Go("Admin");
            result = await users.RemoveFromRolesAsync(account, current);
            if (result.Succeeded) result = await users.AddToRoleAsync(account, role);
        }
        if (!result.Succeeded) return Error(result, "Admin");
        result = await users.UpdateSecurityStampAsync(account);
        if (!result.Succeeded) return Error(result, "Admin");
        await transaction.CommitAsync();
        return Go("Admin", "Account updated.");
    }
}

public class Connection
{
    public string Id { get; set; } = "";
    public string Sender { get; set; } = "";
    public string Receiver { get; set; } = "";
    public bool Accepted { get; set; }
}
