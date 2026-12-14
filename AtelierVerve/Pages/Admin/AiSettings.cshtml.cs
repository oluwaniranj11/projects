using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class AiSettingsModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly AiAssistantService _ai;
    private readonly AuditService _audit;

    public AiSettingsModel(ApplicationDbContext db, AiAssistantService ai, AuditService audit)
    {
        _db = db;
        _ai = ai;
        _audit = audit;
    }

    [BindProperty]
    public string? GeminiApiKey { get; set; }

    [BindProperty]
    public string GeminiModel { get; set; } = "gemini-2.5-flash";

    [BindProperty]
    public string? GroqApiKey { get; set; }

    [BindProperty]
    public string GroqModel { get; set; } = "llama-3.3-70b-versatile";

    [BindProperty]
    public string? OllamaUrl { get; set; }

    [BindProperty]
    public string OllamaModel { get; set; } = "llama3.2";

    [TempData]
    public string? StatusMessage { get; set; }

    public string ActiveProvider { get; set; } = "Atelier-BuiltIn (No API key configured yet)";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!User.IsInRole("SuperAdmin"))
            return Forbid();

        GeminiApiKey = await _ai.GetConfigValueAsync("AI:GeminiApiKey");
        GeminiModel = await _ai.GetConfigValueAsync("AI:GeminiModel") ?? "gemini-2.5-flash";
        GroqApiKey = await _ai.GetConfigValueAsync("AI:GroqApiKey");
        GroqModel = await _ai.GetConfigValueAsync("AI:GroqModel") ?? "llama-3.3-70b-versatile";
        OllamaUrl = await _ai.GetConfigValueAsync("AI:OllamaUrl");
        OllamaModel = await _ai.GetConfigValueAsync("AI:OllamaModel") ?? "llama3.2";

        ActiveProvider = !string.IsNullOrWhiteSpace(GeminiApiKey)
            ? $"Google Gemini Free Tier ({GeminiModel})"
            : !string.IsNullOrWhiteSpace(GroqApiKey)
                ? $"Groq Free Tier ({GroqModel})"
                : !string.IsNullOrWhiteSpace(OllamaUrl)
                    ? $"Local Ollama ({OllamaModel})"
                    : "Atelier-BuiltIn (Conversational Fallback + Automations)";

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!User.IsInRole("SuperAdmin"))
            return Forbid();

        await UpsertSettingAsync("AI:GeminiApiKey", GeminiApiKey);
        await UpsertSettingAsync("AI:GeminiModel", string.IsNullOrWhiteSpace(GeminiModel) ? "gemini-2.5-flash" : GeminiModel);
        await UpsertSettingAsync("AI:GroqApiKey", GroqApiKey);
        await UpsertSettingAsync("AI:GroqModel", string.IsNullOrWhiteSpace(GroqModel) ? "llama-3.3-70b-versatile" : GroqModel);
        await UpsertSettingAsync("AI:OllamaUrl", OllamaUrl);
        await UpsertSettingAsync("AI:OllamaModel", string.IsNullOrWhiteSpace(OllamaModel) ? "llama3.2" : OllamaModel);

        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "UpdateAiSettings", "SystemSetting", "AI", "Updated free LLM provider settings");
        StatusMessage = "AI provider settings saved. Atelier AI now uses your configured provider immediately.";
        return RedirectToPage();
    }

    private async Task UpsertSettingAsync(string key, string? value)
    {
        var clean = value?.Trim() ?? string.Empty;
        var row = await _db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key);
        if (row is null)
        {
            _db.SystemSettings.Add(new SystemSetting { Key = key, Value = clean });
        }
        else
        {
            row.Value = clean;
            row.UpdatedAt = DateTime.UtcNow;
        }
    }
}
