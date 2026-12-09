using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using UCEMS.Core.Constants;
using UCEMS.Core.Entities;
using UCEMS.Core.Services.Interfaces;
using UCEMS.Web.ViewModels;

namespace UCEMS.Web.Controllers;

/// <summary>
/// Handles student login, dedicated admin login, sign-out, session status checks, and student self-registration
/// with backend-generated Student IDs using ASP.NET Core Identity.
/// </summary>
public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IStudentIdGenerator _studentIdGenerator;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IStudentIdGenerator studentIdGenerator)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _studentIdGenerator = studentIdGenerator;
    }

    /// <summary>
    /// Shows the student/general login page, or redirects to the user's dashboard if already signed in.
    /// </summary>
    [HttpGet, AllowAnonymous]
    public IActionResult Login(string? returnUrl = null, bool deactivated = false)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToDashboard();

        ViewData["ReturnUrl"] = returnUrl;
        if (deactivated)
        {
            ViewBag.DeactivatedMessage = "Your account has been deactivated by an administrator.";
        }
        return View();
    }

    /// <summary>
    /// Signs the user in. Unknown and inactive accounts get the same generic error, and 5 failed attempts lock the account.
    /// </summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.FindByEmailAsync(model.Email.Trim());
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            var roles = await _userManager.GetRolesAsync(user);
            return roles.Contains(AppRoles.AcademicAdmin)
                ? RedirectToAction("AdminDashboard", "Home")
                : RedirectToAction("StudentDashboard", "Home");
        }

        ModelState.AddModelError(string.Empty,
            result.IsLockedOut ? "Account locked due to failed attempts. Try again later." : "Invalid email or password.");
        return View(model);
    }

    /// <summary>
    /// Shows the dedicated Academic Administrator login page.
    /// Signed-in students are denied access; signed-in admins are redirected to the Admin Dashboard.
    /// </summary>
    [HttpGet, AllowAnonymous]
    [Route("Account/AdminLogin")]
    [Route("Admin/Login")]
    public IActionResult AdminLogin(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return User.IsInRole(AppRoles.AcademicAdmin)
                ? RedirectToAction("AdminDashboard", "Home")
                : RedirectToAction(nameof(AccessDenied));
        }

        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    /// <summary>
    /// Authenticates an Academic Administrator securely. Students and inactive users are refused without issuing a session cookie.
    /// </summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    [Route("Account/AdminLogin")]
    [Route("Admin/Login")]
    public async Task<IActionResult> AdminLogin(LoginViewModel model, string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.FindByEmailAsync(model.Email.Trim());
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Invalid administrator email or password.");
            return View(model);
        }

        var passwordCheck = await _signInManager.CheckPasswordSignInAsync(user, model.Password, lockoutOnFailure: true);
        if (passwordCheck.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Account locked due to failed attempts. Try again later.");
            return View(model);
        }

        if (!passwordCheck.Succeeded)
        {
            ModelState.AddModelError(string.Empty, "Invalid administrator email or password.");
            return View(model);
        }

        if (!await _userManager.IsInRoleAsync(user, AppRoles.AcademicAdmin))
        {
            ModelState.AddModelError(string.Empty, "Access denied. This portal is restricted to Academic Administrators.");
            return View(model);
        }

        await _signInManager.SignInAsync(user, model.RememberMe);

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return LocalRedirect(returnUrl);

        return RedirectToAction("AdminDashboard", "Home");
    }

    /// <summary>
    /// Signs the user out and returns to the appropriate login page.
    /// </summary>
    [HttpPost, Authorize, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        var wasAdmin = User.IsInRole(AppRoles.AcademicAdmin);
        await _signInManager.SignOutAsync();
        return wasAdmin ? RedirectToAction(nameof(AdminLogin)) : RedirectToAction(nameof(Login));
    }

    /// <summary>
    /// Lightweight session heartbeat used by the client UI to detect server-side account deactivation immediately.
    /// Deactivated sessions are rejected in <c>OnValidatePrincipal</c> with HTTP 401 before reaching this action.
    /// </summary>
    [HttpGet, Authorize]
    public IActionResult SessionStatus() => Ok(new { active = true });

    /// <summary>
    /// Shows the access denied page with HTTP 403.
    /// </summary>
    [HttpGet, AllowAnonymous]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    private IActionResult RedirectToDashboard() =>
        User.IsInRole(AppRoles.AcademicAdmin)
            ? RedirectToAction("AdminDashboard", "Home")
            : RedirectToAction("StudentDashboard", "Home");

    /// <summary>
    /// Shows the student registration form, or redirects to the dashboard if already signed in.
    /// </summary>
    [HttpGet, AllowAnonymous]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToDashboard();
        return View();
    }

    /// <summary>
    /// Creates a student account with an automatically backend-generated Student ID (STU-YYYY-NNNN) and signs it in.
    /// Student ID and Student role are ALWAYS generated/assigned server-side and cannot be forged via request payloads.
    /// </summary>
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View(model);

        var email = model.Email.Trim();

        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email already exists.");
            return View(model);
        }

        const int maxAttempts = 3;
        ApplicationUser? createdUser = null;
        IdentityResult? lastResult = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var generatedStudentId = await _studentIdGenerator.GenerateNextStudentIdAsync(ct);

            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FullName = model.FullName.Trim(),
                StudentRollNumber = generatedStudentId,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            try
            {
                lastResult = await _userManager.CreateAsync(user, model.Password);
                if (lastResult.Succeeded)
                {
                    createdUser = user;
                    break;
                }
                break;
            }
            catch (DbUpdateException) when (attempt < maxAttempts)
            {
                // Retry once more if another concurrent registration claimed the same generated Student ID.
            }
        }

        if (createdUser is null)
        {
            if (lastResult is not null)
            {
                foreach (var err in lastResult.Errors)
                {
                    if (err.Code.Contains("Password", StringComparison.OrdinalIgnoreCase))
                        ModelState.AddModelError(nameof(model.Password), err.Description);
                    else if (err.Code.Contains("Email", StringComparison.OrdinalIgnoreCase))
                        ModelState.AddModelError(nameof(model.Email), err.Description);
                    else
                        ModelState.AddModelError(string.Empty, err.Description);
                }
            }
            else
            {
                ModelState.AddModelError(string.Empty, "Could not complete registration right now. Please try again.");
            }
            return View(model);
        }

        // ALWAYS assign Student role server-side!
        await _userManager.AddToRoleAsync(createdUser, AppRoles.Student);
        await _signInManager.SignInAsync(createdUser, isPersistent: false);

        TempData["Success"] = $"Welcome, {createdUser.FullName}! Your student account has been created. Your Student ID is {createdUser.StudentRollNumber}.";
        return RedirectToAction("StudentDashboard", "Home");
    }
}