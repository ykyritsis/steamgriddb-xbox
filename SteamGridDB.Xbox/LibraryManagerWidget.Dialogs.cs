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
using SteamGridDB.Xbox.Services;
using SteamGridDB.Xbox.Services.LibraryManager;

namespace SteamGridDB.Xbox
{
    // Dialogs: name and program of a game, the folder browser, and settings.
    public sealed partial class LibraryManagerWidget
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

        private ContentDialog CreateDialog(string title, object content, string primaryButtonText, string secondaryButtonText = "")
        {
            var buttonStyle = (Style)Resources["ContentDialogButtonStyle"];

            var dialog = new ContentDialog
            {
                Title = title,
                Content = content,
                PrimaryButtonText = primaryButtonText,
                SecondaryButtonText = secondaryButtonText,
                CloseButtonText = "Cancel",
                RequestedTheme = ElementTheme.Dark,
                Style = (Style)Resources["DarkContentDialogStyle"],
                PrimaryButtonStyle = buttonStyle,
                SecondaryButtonStyle = buttonStyle,
                CloseButtonStyle = buttonStyle
            };

            if (Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.Foundation.UniversalApiContract", 8))
            {
                dialog.XamlRoot = Content.XamlRoot;
            }

            return dialog;
        }

        private static TextBlock CreateLabel(string text) => new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)),
            TextWrapping = TextWrapping.Wrap
        };

        #region Name and program

        /// <summary>
        /// Lets the user confirm or change a game's name and program. Confirming also ticks the game.
        /// </summary>
        private async Task EditGameAsync(LibraryGameRow row)
        {
            if (busy || dialogOpen)
            {
                return;
            }

            string title = row.Title;
            List<ExeCandidate> programs = row.Game.Executables.ToList();
            ExeCandidate program = row.Executable;

            while (true)
            {
                var nameBox = new TextBox { Header = "Name", Text = title, IsSpellCheckEnabled = false };
                var content = new StackPanel { Spacing = 12 };
                content.Children.Add(nameBox);

                List<string> suggestions = row.Suggestions.Where(s => !string.Equals(s, title, StringComparison.Ordinal)).ToList();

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

                    content.Children.Add(CreateLabel("Program that starts the game"));
                    content.Children.Add(options);
                }
                else
                {
                    content.Children.Add(CreateLabel($"Starts with {row.Game.Source}"));
                }

                ContentDialogResult result = await ShowDialogAsync(CreateDialog(
                    "Name and program",
                    new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 14, 0) },
                    "Use this",
                    program != null ? "Other program" : string.Empty));

                title = nameBox.Text.Trim();

                if (result == ContentDialogResult.Secondary)
                {
                    string picked = await BrowseAsync(Path.GetDirectoryName(program.Path), true);

                    if (picked != null)
                    {
                        program = new ExeCandidate { Path = picked, RelativePath = picked };
                    }

                    continue;
                }

                if (result != ContentDialogResult.Primary || title.Length == 0)
                {
                    return;
                }

                break;
            }

            GameChoice choice = store.GetChoice(row.Game.Key);
            choice.Title = title;
            choice.ExePath = program?.Path ?? string.Empty;
            choice.Ticked = true;

            row.Title = title;
            row.Executable = program;
            row.IsExecutableSure = true;
            row.IsTitleSure = true;
            row.IsTicked = true;

            UpdateAddButton();
            await store.SaveAsync();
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
            string picked = null;

            var pathText = new TextBlock { FontWeight = Windows.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var upButton = new Button { Content = "Up one level", Style = (Style)Resources["ContentDialogButtonStyle"] };
            var list = new ListView { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, Height = 280 };

            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(pathText);
            content.Children.Add(upButton);
            content.Children.Add(list);

            ContentDialog dialog = CreateDialog(pickProgram ? "Choose the program" : "Choose a folder", content, pickProgram ? string.Empty : "Use this folder");

            async Task OpenAsync(string folder)
            {
                string path = folder.Length == 0 ? folder : folder.TrimEnd('\\') + "\\";
                List<FileItem> items = path.Length == 0 ? null : await Task.Run(() => NativeFiles.List(path));

                if (items == null)
                {
                    // The list of drives
                    path = string.Empty;
                    items = (await Task.Run(() => GetDrives())).Select(d => new FileItem { Name = d, Path = d, IsFolder = true }).ToList();
                }

                current = path;
                pathText.Text = path.Length == 0 ? "This PC" : path;
                upButton.IsEnabled = path.Length > 0;
                dialog.IsPrimaryButtonEnabled = path.Length > 0;

                list.ItemsSource = items
                    .Where(i => i.IsFolder ? !i.Name.StartsWith("$") : pickProgram && i.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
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

        #region Settings

        private async void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            if (busy || dialogOpen || store == null)
            {
                return;
            }

            var keyBox = new PasswordBox { Header = "SteamGridDB API key", Password = AppSettings.SteamGridDbApiKey ?? string.Empty };
            var recompSwitch = new ToggleSwitch { Header = "Include RecompLauncher games", IsOn = store.IncludeRecompLauncher };
            var forgetBox = new CheckBox { Content = "Forget the names, programs and ticks I chose" };

            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(keyBox);
            content.Children.Add(CreateLabel("Used for names and covers, and shared with the artwork widget. Without it, the console stores are used. Get one at steamgriddb.com > Preferences > API."));
            content.Children.Add(recompSwitch);
            content.Children.Add(CreateLabel("Recomps start through RecompLauncher, so achievements and play time keep working. Games start faster with its Close to tray setting on (Settings > General > When you close the window)."));
            content.Children.Add(forgetBox);

            if (await ShowDialogAsync(CreateDialog("Settings", new ScrollViewer { Content = content, Padding = new Thickness(0, 0, 14, 0) }, "Save")) != ContentDialogResult.Primary)
            {
                return;
            }

            await RunAsync(async () =>
            {
                if (keyBox.Password.Trim() != (AppSettings.SteamGridDbApiKey ?? string.Empty))
                {
                    AppSettings.SteamGridDbApiKey = keyBox.Password;
                }

                store.IncludeRecompLauncher = recompSwitch.IsOn;

                if (forgetBox.IsChecked == true)
                {
                    store.Games.Clear();
                }

                await store.SaveAsync();
                await ScanAsync(false);
            });
        }

        #endregion
    }
}
