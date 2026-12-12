using System.Collections.Generic;
using System.ComponentModel;
using System.IO;

using Windows.UI;
using Windows.UI.Xaml.Media;

using SteamGridDB.Xbox.Services.LibraryManager;

namespace SteamGridDB.Xbox.Models
{
    /// <summary>
    /// One detected game on the Add games tab.
    /// </summary>
    public class LibraryGameRow : INotifyPropertyChanged
    {
        private static readonly Color sureColour = Color.FromArgb(0xFF, 0x6C, 0xCB, 0x6E);
        private static readonly Color askColour = Color.FromArgb(0xFF, 0xE0, 0xB0, 0x60);

        private string title;
        private string note = string.Empty;
        private bool isTicked;
        private bool isTitleSure;
        private bool isLookingUp;
        private ExeCandidate executable;

        public event PropertyChangedEventHandler PropertyChanged;

        public ScannedGame Game { get; set; }

        /// <summary>Other titles the game could have.</summary>
        public List<string> Suggestions { get; set; } = new List<string>();

        public bool IsExecutableSure { get; set; }

        /// <summary>The Xbox app already has this game, or it is a second copy; shown below the added games.</summary>
        public bool IsListed { get; set; }

        public string Title
        {
            get => title;
            set
            {
                title = value;
                NotifyAll();
            }
        }

        /// <summary>The program to start; null for games started through a launcher.</summary>
        public ExeCandidate Executable
        {
            get => executable;
            set
            {
                executable = value;
                NotifyAll();
            }
        }

        public bool IsTicked
        {
            get => isTicked;
            set
            {
                isTicked = value;
                NotifyAll();
            }
        }

        public bool IsTitleSure
        {
            get => isTitleSure;
            set
            {
                isTitleSure = value;
                NotifyAll();
            }
        }

        public bool IsLookingUp
        {
            get => isLookingUp;
            set
            {
                isLookingUp = value;
                NotifyAll();
            }
        }

        /// <summary>Why the game is not ticked, when it is not simply the user's choice.</summary>
        public string Note
        {
            get => note;
            set
            {
                note = value;
                NotifyAll();
            }
        }

        public bool NeedsChoice => !IsLookingUp && !(IsTitleSure && IsExecutableSure);

        public string Detail
        {
            get
            {
                string program = Executable == null ? $"Starts with {Game.Source}" : Path.GetFileName(Executable.Path) + (Game.Source.Length > 0 ? $" ({Game.Source})" : string.Empty);

                if (IsLookingUp)
                {
                    return program;
                }

                if (IsListed && !IsTicked)
                {
                    return $"{program} - {Note}";
                }

                if (!IsExecutableSure)
                {
                    return $"{program} - is this the right program?";
                }

                return !IsTitleSure ? $"{program} - is this the right name?" : Note.Length > 0 ? $"{program} - {Note}" : program;
            }
        }

        // Completed (circled tick) or Unknown (circled question mark)
        public string StatusGlyph => NeedsChoice ? "" : "";

        public SolidColorBrush StatusBrush => new SolidColorBrush(NeedsChoice ? askColour : sureColour);

        public double StatusOpacity => IsLookingUp ? 0.3 : 1;

        public string EditLabel => $"Change name or program of {Title}";

        private void NotifyAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}
