using CommunityToolkit.Mvvm.ComponentModel;
using Helabill.App.ViewModels;
using Helabill.App.ViewModels.Dialogs;

namespace Helabill.App.Services;

/// <summary>
/// In-window modal dialogs (dimmed overlay + card). Only one dialog is shown at a time; nested requests queue.
/// </summary>
public sealed partial class DialogService : ObservableObject
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    [ObservableProperty]
    private DialogViewModel? _active;

    public async Task<bool> ShowAsync(DialogViewModel dialog)
    {
        await _gate.WaitAsync();
        try
        {
            Active = dialog;
            return await dialog.Completion;
        }
        finally
        {
            Active = null;
            _gate.Release();
        }
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "Confirm", bool destructive = false,
        string cancelText = "Cancel") =>
        ShowAsync(new ConfirmDialogViewModel(title, message, confirmText, cancelText, destructive));

    public Task AlertAsync(string title, string message) =>
        ShowAsync(new ConfirmDialogViewModel(title, message, "OK", null, false));

    /// <summary>Three-way prompt used for unsaved changes. Returns null when cancelled.</summary>
    public async Task<bool?> AskSaveChangesAsync(string what)
    {
        var dialog = new ConfirmDialogViewModel("Unsaved changes", $"Do you want to save your changes to {what}?", "Save", "Discard", false)
        {
            ShowDismiss = true,
        };
        var result = await ShowAsync(dialog);
        if (dialog.Dismissed) return null;
        return result;
    }
}
