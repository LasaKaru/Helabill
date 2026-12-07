namespace Helabill.App.ViewModels;

/// <summary>Segoe Fluent Icons / MDL2 glyphs used across the app (one place, consistent iconography).</summary>
public static class Icons
{
    public const string Dashboard = "";
    public const string Invoice = "";
    public const string Estimate = "";
    public const string Clients = "";
    public const string Client = "";
    public const string Products = "";
    public const string Reports = "";
    public const string Settings = "";
    public const string Add = "";
    public const string Search = "";
    public const string Payment = "";
    public const string Send = "";
    public const string Mail = "";
    public const string Phone = "";
    public const string Location = "";
    public const string Edit = "";
    public const string Delete = "";
    public const string Copy = "";
    public const string Pdf = "";
    public const string Print = "";
    public const string Convert = "";
    public const string Check = "";
    public const string Accept = "";
    public const string Decline = "";
    public const string Clock = "";
    public const string Warning = "";
    public const string Info = "";
    public const string History = "";
    public const string Attach = "";
    public const string Backup = "";
    public const string Business = "";
    public const string View = "";
    public const string Tag = "";
    public const string Undo = "";
}

public sealed record EditorRequest(Helabill.Core.Models.DocumentKind Kind, long? DocumentId = null, long? ClientId = null);
