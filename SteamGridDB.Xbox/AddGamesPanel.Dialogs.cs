using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Models;
using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox
{
    // Dialogs: name and program of a game, and the folder browser.
    public sealed partial class AddGamesPanel
    {
        // Only one ContentDialog can be open at a time
        private bool dialogOpen;

        private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
        {
            if (dialogOpen)
            {
                return ContentDialogResult.None;
            }

            dialogOpen = true;

            try
            {
                return await dialog.ShowAsync();
            }
            finally
            {
                dialogOpen = false;
            }
        }

        private static TextBlock CreateLabel(string text) => new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(0xFF, 0x9A, 0x9C, 0xA1)),
            TextWrapping = TextWrapping.Wrap
        };

        #region Name and program

        private class GameEdit
        {
            public string Title { get; set; }

            /// <summary>Null when the game keeps starting through its launcher.</summary>
            public ExeCandidate Program { get; set; }

            public bool WantsArtwork { get; set; }
        }

        /// <summary>
        /// Lets the user confirm or change a new game's name and program. Confirming also ticks the game.
        /// </summary>
        private async Task EditGameAsync(LibraryGameRow row)
        {
            GameEdit edit = await AskNameAndProgramAsync("Name and program", row.Title, row.Suggestions, row.Game.Executables, row.Executable, $"Starts with {row.Game.Source}", false);

            if (edit == null)
            {
                return;
            }

            GameChoice choice = store.GetChoice(row.Game.Key);
            choice.Title = edit.Title;
            choice.ExePath = edit.Program?.Path ?? string.Empty;
            choice.Ticked = true;

            row.Title = edit.Title;
            row.Executable = edit.Program;
            row.IsExecutableSure = true;
            row.IsTitleSure = true;
            row.IsTicked = true;

            UpdateAddButton();
            await store.SaveAsync();
        }

        /// <summary>
        /// Edits a game that is already in the Xbox app: its name, the file it starts with, or its artwork.
        /// </summary>
        private async Task EditAddedGameAsync(AddedGameRow row, Button opener)
        {
            CustomGameEntry entry = row.Game.Entry;
            string file = LaunchTarget.GetFile(entry);
            ExeCandidate current = file == null ? null : new ExeCandidate { Path = file, RelativePath = Path.GetFileName(file) };
            List<ExeCandidate> programs = row.Game.Replacement?.Executables ?? new List<ExeCandidate>();
            ExeCandidate start = row.Game.Problem != null && programs.Count > 0 ? programs[0] : current;

            GameEdit edit = await AskNameAndProgramAsync("Edit game", entry.Title, new List<string>(), programs, start, LaunchTarget.Describe(entry), row.Cover != null);

            if (edit == null)
            {
                return;
            }

            if (edit.WantsArtwork)
            {
                await host.EditArtworkAsync(row.Cover, opener);

                return;
            }

            var change = new CustomGameEntry
            {
                Id = entry.Id,
                Title = edit.Title,
                InstallLocation = entry.InstallLocation,
                ExecutableName = entry.ExecutableName,
                ExecutableCommandArgs = entry.ExecutableCommandArgs
            };

            bool sameProgram = edit.Program == null || string.Equals(edit.Program.Path, file, StringComparison.OrdinalIgnoreCase);

            if (!sameProgram && !LaunchTarget.Apply(change, edit.Program.Path, LaunchTarget.KeepArguments(entry, edit.Program.Arguments)))
            {
                ShowStatus("That shortcut has no link that can be used");

                return;
            }

            if (!sameProgram || edit.Title != entry.Title)
            {
                await ChangeLibraryAsync(() => SaveChangesAsync(new List<CustomGameEntry> { change }));
            }
        }

        /// <param name="launcherText">Shown while the game has no program of its own.</param>
        /// <returns>Null when cancelled.</returns>
        private async Task<GameEdit> AskNameAndProgramAsync(string heading, string title, List<string> otherTitles, List<ExeCandidate> candidates, ExeCandidate program, string launcherText, bool offerArtwork)
        {
            if (busy || dialogOpen)
            {
                return null;
            }

            List<ExeCandidate> programs = candidates.ToList();
            bool wantsArtwork = false;

            while (true)
            {
                var nameBox = new TextBox { Header = "Name", Text = title, IsSpellCheckEnabled = false };
                nameBox.GotFocus += host.GameSearchBox_GotFocus;
                nameBox.LostFocus += host.GameSearchBox_LostFocus;
                var content = new StackPanel { Spacing = 12 };
                content.Children.Add(nameBox);

                List<string> suggestions = otherTitles.Where(s => !string.Equals(s, title, StringComparison.Ordinal)).ToList();

                if (suggestions.Count > 0)
                {
                    var list = new ListView { ItemsSource = suggestions, SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 160 };
                    list.ItemClick += (s, e) => nameBox.Text = (string)e.ClickedItem;
                    content.Children.Add(CreateLabel("Pick a match, or type the name yourself"));
                    content.Children.Add(list);
                }

                if (program != null)
                {
                    if (!programs.Any(p => string.Equals(p.Path, program.Path, StringComparison.OrdinalIgnoreCase)))
                    {
                        programs.Insert(0, program);
                    }

                    var options = new StackPanel();

                    foreach (ExeCandidate candidate in programs)
                    {
                        string size = candidate.Size > 0 ? $" ({candidate.Size / 1048576.0:0.#} MB)" : string.Empty;

                        var option = new RadioButton
                        {
                            Content = new TextBlock { Text = candidate.RelativePath + size, TextWrapping = TextWrapping.Wrap },
                            GroupName = "Program",
                            IsChecked = string.Equals(candidate.Path, program.Path, StringComparison.OrdinalIgnoreCase)
                        };

                        option.Checked += (s, e) => program = candidate;
                        options.Children.Add(option);
                    }

                    content.Children.Add(CreateLabel("File that starts the game"));
                    content.Children.Add(options);
                }
                else
                {
                    content.Children.Add(CreateLabel(launcherText));
                }

                ContentDialog dialog = host.CreateDialog(heading, new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 14, 0) }, "Save", "Choose file");

                if (offerArtwork)
                {
                    var artworkButton = new Button { Content = "Change artwork", HorizontalAlignment = HorizontalAlignment.Stretch, Height = 36, CornerRadius = new CornerRadius(4) };

                    artworkButton.Click += (s, e) =>
                    {
                        wantsArtwork = true;
                        dialog.Hide();
                    };

                    content.Children.Add(artworkButton);
                }

                ContentDialogResult result = await ShowDialogAsync(dialog);

                title = nameBox.Text.Trim();

                if (wantsArtwork)
                {
                    return new GameEdit { WantsArtwork = true };
                }

                if (result == ContentDialogResult.Secondary)
                {
                    string picked = await BrowseAsync(program == null ? string.Empty : Path.GetDirectoryName(program.Path), true);

                    if (picked != null)
                    {
                        program = new ExeCandidate { Path = picked, RelativePath = picked };
                    }

                    continue;
                }

                return result == ContentDialogResult.Primary && title.Length > 0 ? new GameEdit { Title = title, Program = program } : null;
            }
        }

        #endregion

        #region Folder browser

        /// <summary>
        /// Picks a folder or a program inside the widget. The Windows picker opens behind Game Bar and cannot be used
        /// with a controller.
        /// </summary>
        /// <returns>The folder (ending in a backslash) or program path, or null when cancelled.</returns>
        private async Task<string> BrowseAsync(string start, bool pickProgram)
        {
            string current = (start ?? string.Empty).Trim();

            // A game's old folder may be gone: open the closest one that is left
            while (pickProgram && current.Length > 3 && !NativeFiles.FolderExists(current))
            {
                current = Path.GetDirectoryName(current.TrimEnd('\\')) ?? string.Empty;
            }

            string picked = null;

            var pathText = new TextBlock { FontWeight = Windows.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var upButton = new Button { Content = "Up one level" };
            var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Height = 280 };

            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(pathText);
            content.Children.Add(upButton);
            content.Children.Add(list);

            ContentDialog dialog = host.CreateDialog(pickProgram ? "Choose the file that starts the game" : "Choose a folder", content, pickProgram ? string.Empty : "Use this folder");

            async Task OpenAsync(string folder)
            {
                string path = folder.Length == 0 ? folder : folder.TrimEnd('\\') + "\\";
                List<FileItem> items = path.Length == 0 ? null : await Task.Run(() => NativeFiles.List(path));

                if (items == null)
                {
                    // The list of drives
                    path = string.Empty;
                    items = (await Task.Run(() => NativeFiles.GetDrives())).Select(d => new FileItem { Name = d, Path = d, IsFolder = true }).ToList();
                }

                current = path;
                pathText.Text = path.Length == 0 ? "This PC" : path;
                upButton.IsEnabled = path.Length > 0;
                dialog.IsPrimaryButtonEnabled = path.Length > 0;

                list.ItemsSource = items
                    .Where(i => i.IsFolder ? !i.Name.StartsWith("$") : pickProgram && LaunchTarget.IsSupported(i.Name))
                    .OrderBy(i => !i.IsFolder)
                    .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }

            upButton.Click += async (s, e) => await OpenAsync(Path.GetDirectoryName(current.TrimEnd('\\')) is string parent && current.Length > 3 ? parent : string.Empty);

            list.ItemClick += async (s, e) =>
            {
                var item = (FileItem)e.ClickedItem;

                if (item.IsFolder)
                {
                    await OpenAsync(item.Path);
                }
                else
                {
                    picked = item.Path;
                    dialog.Hide();
                }
            };

            await OpenAsync(current);

            ContentDialogResult result = await ShowDialogAsync(dialog);

            return pickProgram ? picked : result == ContentDialogResult.Primary && current.Length > 0 ? current : null;
        }

        #endregion
    }
}
