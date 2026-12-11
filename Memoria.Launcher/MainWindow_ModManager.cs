using System;
using Memoria.Launcher.Controller;
using Memoria.Launcher.Utils.Archives;
using Memoria.Launcher.Utils.Catalog;
using Memoria.Launcher.Utils.Downloads;
using Memoria.Launcher.Utils.Mods;
using Memoria.Launcher.Utils.ModValidation;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using MethodInvoker = System.Windows.Forms.MethodInvoker;

namespace Memoria.Launcher
{
    public partial class MainWindow : Window, IComponentConnector
    {
        private const double ModUpdateIconSlotWidth = 30;
        private const double ModIncompatibilityIconSlotWidth = 32;

        public static readonly String[] OutdatedModsVersions = // "ModName_Version"
        {
            "Alternate Fantasy_6.0",
            "Alternate Fantasy_6.1",
            "Alternate Fantasy_6.2",
            "Alternate Fantasy_6.3",
            "Alternate Fantasy_6.4",
            "Alternate Fantasy_6.5",
            "Trance Seek_0.3.20",
            "Trance Seek_0.3.21",
            "Trance Seek_0.3.22",
            "Trance Seek_0.3.23",
            "Playable Character Pack_1.0",
            "Playable Character Pack_1.1",
        };

        private readonly string UpdateEmoji = "⏫";
        private readonly string NewEmoji = "🆕";
        private readonly string ConflictEmoji = "✖️";
        private readonly string WaitingEmoji = "⌛";
        private readonly string InstalledEmoji = "✔️";
        private readonly string ActiveEmoji = "☑️";

        public ObservableCollection<Mod> ModListInstalled { get; } = new ObservableCollection<Mod>();
        public ObservableCollection<Mod> ModListCatalog { get; private set; } = new ObservableCollection<Mod>();
        public ObservableCollection<Mod> DownloadList { get; } = new ObservableCollection<Mod>();
        public String StatusMessage = "";

        private CancellationTokenSource ExtractionCancellationToken = new CancellationTokenSource();

        private ICollectionView _modListInstalledView;
        private string _searchText = "";

        private ICollectionView _modListCatalogView;
        private string _searchCatalogText = "";

        public string SearchModsText
        {
            get { return _searchText; }
            set
            {
                if (_searchText != value)
                {
                    _searchText = value;
                    if (_modListInstalledView != null)
                    {
                        _modListInstalledView.Refresh();
                    }
                }
            }
        }

        public string SearchCatalogText
        {
            get { return _searchCatalogText; }
            set
            {
                if (_searchCatalogText != value)
                {
                    _searchCatalogText = value;
                    if (_modListCatalogView != null)
                    {
                        _modListCatalogView.Refresh();
                    }
                }
            }
        }


        private void ModManagerWindow_KeyUp(Object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Delete) Uninstall();
        }

        private Boolean previousTabWasMod = false;
        private void Tabs_SelectionChanged(object sender, MouseButtonEventArgs e)
        {
            if (!previousTabWasMod && ModManagerTab.IsSelected)
            {
                AnimateHeight(ContentTabControl, 520, 590, TimeSpan.FromMilliseconds(500));
                AnimateMargin(LogoImage, new Thickness(20, -53, 0, 0), new Thickness(20, -20, 0, 0), TimeSpan.FromMilliseconds(500));
                AnimateHeight(LogoImage, 250, 125, TimeSpan.FromMilliseconds(500));
                AnimateScale(PlayAndUpdatePanelScale, 1.0, 0.65, TimeSpan.FromMilliseconds(500));
                previousTabWasMod = true;

                // Refresh placeholders when Mods tab is selected
                RefreshModsPlaceholders();
            }
            else if (previousTabWasMod && !ModManagerTab.IsSelected)
            {
                AnimateHeight(ContentTabControl, 590, 520, TimeSpan.FromMilliseconds(500));
                AnimateMargin(LogoImage, new Thickness(20, -20, 0, 0), new Thickness(20, -53, 0, 0), TimeSpan.FromMilliseconds(500));
                AnimateHeight(LogoImage, 125, 250, TimeSpan.FromMilliseconds(500));
                AnimateScale(PlayAndUpdatePanelScale, 0.65, 1.0, TimeSpan.FromMilliseconds(500));
                previousTabWasMod = false;
            }

            // Also refresh placeholders when inner tabs change
            if (tabCtrlMain != null)
            {
                RefreshModsPlaceholders();
            }
        }

        public void RefreshModsPlaceholders()
        {
            // Refresh BOTH placeholders when language changes
            if (txtSearchMods != null)
            {
                TextBoxHelper.RefreshPlaceholder(txtSearchMods);
            }
            if (txtSearchCatalog != null)
            {
                TextBoxHelper.RefreshPlaceholder(txtSearchCatalog);
            }
        }

        public void InitializeModsListView()
        {
            // Create a CollectionViewSource for the ModListInstalled
            _modListInstalledView = CollectionViewSource.GetDefaultView(ModListInstalled);

            // Set up the filter
            _modListInstalledView.Filter = ModFilter;
            _modListInstalledView.CollectionChanged -= ModListInstalledView_CollectionChanged;
            _modListInstalledView.CollectionChanged += ModListInstalledView_CollectionChanged;

            // Bind the view to the ListView
            lstMods.ItemsSource = _modListInstalledView;
            UpdateMyModsIconColumnMinimumWidth();
        }

        private bool ModFilter(object obj)
        {
            if (string.IsNullOrEmpty(_searchText))
                return true;

            Mod mod = obj as Mod;
            if (mod == null || mod.Name == null)
                return true;

            // Case-insensitive search in mod name
            return mod.Name.IndexOf(_searchText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void TxtSearchMods_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                SearchModsText = textBox.Text ?? "";
            }
        }

        public void InitializeCatalogListView()
        {
            // Create a CollectionViewSource for the ModListCatalog
            _modListCatalogView = CollectionViewSource.GetDefaultView(ModListCatalog);

            // Set up the filter
            _modListCatalogView.Filter = CatalogModFilter;

            // Bind the view to the ListView
            lstCatalogMods.ItemsSource = _modListCatalogView;
        }

        private void MyModsIconsHeader_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double minimumWidth = GetMyModsIconColumnMinimumWidth();
            if (e.NewSize.Width < minimumWidth)
                colMyModsIcons.Width = minimumWidth;
        }

        private void ModListInstalledView_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            UpdateMyModsIconColumnMinimumWidth();
        }

        private double GetMyModsIconColumnMinimumWidth()
        {
            double maximumRowWidth = 0;
            if (_modListInstalledView == null)
                return 0;

            foreach (object item in _modListInstalledView)
            {
                if (item is not Mod mod)
                    continue;

                double rowWidth = 0;
                if (!String.IsNullOrEmpty(mod.UpdateIcon))
                    rowWidth += ModUpdateIconSlotWidth;
                if (!String.IsNullOrEmpty(mod.IncompIcon))
                    rowWidth += ModIncompatibilityIconSlotWidth;

                maximumRowWidth = Math.Max(maximumRowWidth, rowWidth);
            }

            return maximumRowWidth;
        }

        private void UpdateMyModsIconColumnMinimumWidth()
        {
            if (colMyModsIcons == null)
                return;

            double minimumWidth = GetMyModsIconColumnMinimumWidth();
            if (colMyModsIcons.ActualWidth < minimumWidth)
                colMyModsIcons.Width = minimumWidth;
        }

        private void RefreshMyModsIconColumnWidth()
        {
            if (colMyModsIcons != null)
                colMyModsIcons.Width = GetMyModsIconColumnMinimumWidth();
        }

        private bool CatalogModFilter(object obj)
        {
            if (string.IsNullOrEmpty(_searchCatalogText))
                return true;

            Mod mod = obj as Mod;
            if (mod == null || mod.Name == null)
                return true;

            // Case-insensitive search in mod name
            return mod.Name.IndexOf(_searchCatalogText, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void TxtSearchCatalog_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                SearchCatalogText = textBox.Text ?? "";
            }
        }

        private void AnimateHeight(FrameworkElement element, double from, double to, TimeSpan duration)
        {
            DoubleAnimation heightAnimation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = new Duration(duration),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            element.BeginAnimation(FrameworkElement.HeightProperty, heightAnimation);
        }

        private void AnimateScale(ScaleTransform transform, double from, double to, TimeSpan duration)
        {
            DoubleAnimation scaleAnimation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = new Duration(duration),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            transform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnimation);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnimation);
        }

        private void AnimateMargin(FrameworkElement element, Thickness from, Thickness to, TimeSpan duration)
        {
            ThicknessAnimation marginAnimation = new ThicknessAnimation
            {
                From = from,
                To = to,
                Duration = new Duration(duration),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };

            element.BeginAnimation(FrameworkElement.MarginProperty, marginAnimation);
        }
        private sealed class ArchiveUpdateIdentity
        {
            public String LastModified { get; set; }
            public String ETag { get; set; }

            public Boolean HasValue =>
                !String.IsNullOrWhiteSpace(LastModified) ||
                !String.IsNullOrWhiteSpace(ETag);
        }

        private async Task<ArchiveUpdateIdentity> GetArchiveUpdateIdentityAsync(Mod mod)
        {
            if (mod == null ||
                String.IsNullOrWhiteSpace(mod.DownloadUrl))
                return null;

            if (!Uri.TryCreate(mod.DownloadUrl, UriKind.Absolute, out Uri uri))
                return null;

            try
            {
                using (CancellationTokenSource cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                using (HttpResponseMessage response = await ResilientHttpClient.SendAsync(
                    ResilientHttpClient.Shared,
                    HttpMethod.Head,
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellation.Token))
                {
                    if (!response.IsSuccessStatusCode)
                        return null;

                    ArchiveUpdateIdentity identity = new ArchiveUpdateIdentity
                    {
                        LastModified = response.Content.Headers.LastModified?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                        ETag = response.Headers.ETag?.ToString()
                    };

                    return identity.HasValue ? identity : null;
                }
            }
            catch
            {

                return null;
            }
        }

        private static String GetArchiveUpdateStateKey(Mod mod, String suffix)
        {
            if (mod == null || String.IsNullOrWhiteSpace(mod.InstallationPath))
                return null;

            Byte[] pathBytes = Encoding.UTF8.GetBytes(mod.InstallationPath);
            using (SHA256 sha256 = SHA256.Create())
            {
                Byte[] hash = sha256.ComputeHash(pathBytes);
                return BitConverter.ToString(hash).Replace("-", String.Empty) + "_" + suffix;
            }
        }

        private static ArchiveUpdateIdentity GetStoredArchiveUpdateIdentity(Mod mod)
        {
            String lastModifiedKey = GetArchiveUpdateStateKey(mod, "LastModified");
            String etagKey = GetArchiveUpdateStateKey(mod, "ETag");

            if (lastModifiedKey == null || etagKey == null)
                return null;

            IniFile ini = IniFile.SettingsIni;

            ArchiveUpdateIdentity identity = new ArchiveUpdateIdentity
            {
                LastModified = ini.GetSetting("ModArchiveUpdate", lastModifiedKey, String.Empty),
                ETag = ini.GetSetting("ModArchiveUpdate", etagKey, String.Empty)
            };

            return identity.HasValue ? identity : null;
        }

        private static void StoreArchiveUpdateIdentity(Mod mod, ArchiveUpdateIdentity identity)
        {
            if (mod == null || identity == null || !identity.HasValue)
                return;

            String lastModifiedKey = GetArchiveUpdateStateKey(mod, "LastModified");
            String etagKey = GetArchiveUpdateStateKey(mod, "ETag");

            if (lastModifiedKey == null || etagKey == null)
                return;

            IniFile ini = IniFile.SettingsIni;

            ini.SetSetting(
                "ModArchiveUpdate",
                lastModifiedKey,
                identity.LastModified ?? String.Empty);

            ini.SetSetting(
                "ModArchiveUpdate",
                etagKey,
                identity.ETag ?? String.Empty);
            ini.Save();
        }

        private static Boolean ArchiveUpdateIdentityMatches(
            ArchiveUpdateIdentity stored,
            ArchiveUpdateIdentity remote)
        {
            if (stored == null || remote == null)
                return true;

            if (!String.IsNullOrWhiteSpace(stored.ETag) &&
                !String.IsNullOrWhiteSpace(remote.ETag))
                return String.Equals(stored.ETag, remote.ETag, StringComparison.Ordinal);

            if (!String.IsNullOrWhiteSpace(stored.LastModified) &&
                !String.IsNullOrWhiteSpace(remote.LastModified))
                return String.Equals(stored.LastModified, remote.LastModified, StringComparison.Ordinal);

            return true;
        }

        private async Task CheckArchiveUpdateTriggersAsync()
        {
            foreach (Mod installedMod in ModListInstalled)
            {
                if (installedMod == null ||
                    String.IsNullOrWhiteSpace(installedMod.Name) ||
                    !installedMod.UseArchiveUpdateCheck)
                    continue;

                Mod catalogMod = Mod.SearchMod(ModListCatalog, installedMod);

                if (catalogMod == null ||
                    String.IsNullOrWhiteSpace(catalogMod.DownloadUrl))
                    continue;

                ArchiveUpdateIdentity remoteIdentity =
                    await GetArchiveUpdateIdentityAsync(catalogMod);

                if (remoteIdentity == null)
                    continue;

                ArchiveUpdateIdentity storedIdentity =
                    GetStoredArchiveUpdateIdentity(installedMod);

                if (storedIdentity == null)
                {
                    StoreArchiveUpdateIdentity(installedMod, remoteIdentity);
                    continue;
                }

                if (ArchiveUpdateIdentityMatches(storedIdentity, remoteIdentity))
                {
                    if (!installedMod.IsOutdated)
                    {
                        installedMod.UpdateIcon = null;
                        installedMod.UpdateTooltip = null;
                    }

                    continue;
                }

                installedMod.IsOutdated = true;
                catalogMod.IsOutdated = true;
                installedMod.UpdateIcon = UpdateEmoji;
                installedMod.UpdateTooltip = (String)Lang.Res["ModEditor.ArchiveUpdateTooltip"];
                AreThereModUpdates = true;
            }

            lstMods.Items.Refresh();
            UpdateMyModsIconColumnMinimumWidth();
        }
        private async Task StoreCurrentArchiveUpdateIdentityAsync(Mod catalogMod)
        {
            if (catalogMod == null ||
                String.IsNullOrWhiteSpace(catalogMod.DownloadUrl))
                return;

            Mod installedMod = Mod.SearchMod(ModListInstalled, catalogMod);

            if (installedMod == null ||
                !installedMod.UseArchiveUpdateCheck)
                return;

            ArchiveUpdateIdentity identity =
                await GetArchiveUpdateIdentityAsync(catalogMod);

            if (identity != null)
                StoreArchiveUpdateIdentity(installedMod, identity);
        }
        private async Task CheckAllModUpdatesAsync()
        {
            CheckOutdatedAndIncompatibleMods();
            await CheckArchiveUpdateTriggersAsync();
        }
        private void CheckOutdatedAndIncompatibleMods()
        {
            try
            {
                IniFile.PreventWrite = true;
                AreThereModUpdates = false;
                AreThereModIncompatibilies = false;

                foreach (Mod mod in ModListInstalled)
                {
                    if (mod == null || mod.Name == null)
                        continue;

                    // reset state
                    mod.UpdateIcon = null;
                    mod.UpdateTooltip = null;
                    mod.IncompIcon = null;
                    mod.ActiveIncompatibleMods = null;

                    if (((mod.Name == "Moguri Mod" || mod.Name == "MoguriFiles") && mod.InstallationPath.Contains("MoguriFiles")) || (mod.Name == "Moguri - 3D textures" && mod.InstallationPath.Contains("Moguri_3Dtextures")))
                    {
                        mod.UpdateIcon = UpdateEmoji;
                        mod.CurrentVersion = Version.Parse("8.3");
                        AreThereModUpdates = true;
                        mod.Description = "Please download the latest Moguri Mod from the catalog and disable/remove this one";
                        mod.UpdateTooltip = "Please download the latest Moguri Mod from the catalog and disable/remove this one";
                    }

                    foreach (Mod catalog_mod in ModListCatalog) // check updates
                    {
                        if (catalog_mod != null && catalog_mod.Name != null && mod.Name == catalog_mod.Name && mod.CurrentVersion != null)
                        {
                            mod.IsOutdated = catalog_mod.IsOutdated = mod.CurrentVersion < catalog_mod.CurrentVersion;
                            if (mod.IsOutdated)
                            {
                                mod.UpdateIcon = UpdateEmoji;
                                mod.UpdateTooltip = (String)Lang.Res["ModEditor.UpdateTooltip"] + catalog_mod.CurrentVersion;
                                AreThereModUpdates = true;
                            }
                            else
                            {
                                mod.UpdateIcon = null;
                                if (catalog_mod.IncompatibleWith != null)
                                    mod.IncompatibleWith = catalog_mod.IncompatibleWith;
                            }
                        }
                    }


                    if (mod.IncompatibleWith != null && mod.IsActive) // Inter-mod compatibility
                    {
                        IEnumerable<String> Incomps = mod.IncompatibleWith.Split(',');
                        foreach (String Incomp in Incomps)
                        {
                            String incompName = Incomp.Trim();
                            foreach (Mod other_mod in ModListInstalled)
                            {
                                if (other_mod == null || other_mod.Name == null)
                                    continue;
                                if (other_mod.Name == incompName && other_mod.IsActive)
                                {
                                    mod.IncompIcon = ConflictEmoji;
                                    other_mod.IncompIcon = ConflictEmoji;

                                    if (mod.ActiveIncompatibleMods == null)
                                        mod.ActiveIncompatibleMods = (String)Lang.Res["ModEditor.ActiveIncompatibleMods"] + other_mod.Name;
                                    else
                                        mod.ActiveIncompatibleMods += ", " + other_mod.Name;

                                    if (other_mod.ActiveIncompatibleMods == null)
                                        other_mod.ActiveIncompatibleMods = (String)Lang.Res["ModEditor.ActiveIncompatibleMods"] + mod.Name;
                                    else
                                        other_mod.ActiveIncompatibleMods += ", " + mod.Name;

                                    AreThereModIncompatibilies = true;
                                }
                            }
                        }
                    }

                    AutoActivateSubMods(mod);

                    String ver = mod.CurrentVersion?.ToString() ?? "0";
                    foreach (String outdated in OutdatedModsVersions) // Memoria compatibility
                    {
                        if (outdated == mod.Name + "_" + ver)
                        {
                            mod.IncompIcon = ConflictEmoji;
                            if (mod.ActiveIncompatibleMods == null)
                                mod.ActiveIncompatibleMods = (String)Lang.Res["ModEditor.IncompatibleWithMemoria"];
                            else
                                mod.ActiveIncompatibleMods += "\n\n" + (String)Lang.Res["ModEditor.IncompatibleWithMemoria"];
                            AreThereModIncompatibilies = true;
                        }
                    }
                }

                lstMods.Items.Refresh();
                UpdateMyModsIconColumnMinimumWidth();
            }
            catch (Exception ex)
            {
                UiHelper.ShowError(Application.Current.MainWindow, ex);
            }
            finally
            {
                IniFile.PreventWrite = false;
            }
        }

        private void AutoActivateSubMods(Mod mod)
        {
            foreach (Mod subMod in mod.SubMod) // submod auto (de)activate based on others
            {
                if (subMod == null || subMod.Name == null)
                    continue;

                Int32 modFoundActive = 0;

                foreach (Mod other_mod in ModListInstalled)
                {
                    if (other_mod == null || other_mod.Name == null)
                        continue;

                    if (other_mod.IsActive && ((subMod.ActivateWithoutMod?.Contains(other_mod.Name) ?? false) || (subMod.ActivateWithMod?.Contains(other_mod.Name) ?? false)))
                        modFoundActive++;
                }

                if (subMod.ActivateWithMod != null)
                    subMod.IsActive = modFoundActive == subMod.ActivateWithMod.Count;
                if (subMod.ActivateWithoutMod != null)
                    subMod.IsActive = modFoundActive == 0;
            }
        }

        private void CheckBox_Click(object sender, RoutedEventArgs e)
        {
            Mod mod = (sender as CheckBox)?.DataContext as Mod;
            ApplyModActivation(mod);
        }

        private void ApplyModActivation(Mod mod)
        {
            if (mod != null && mod.IsActive)
                mod.TryApplyPreset();
            CheckOutdatedAndIncompatibleMods();
            UpdateModSettings();
            RefreshModOptions();
        }

        private void UpdateIcon_Click(object sender, RoutedEventArgs e)
        {
            Mod installedMod = (sender as FrameworkElement)?.DataContext as Mod;
            if (installedMod == null || installedMod.Name == null)
                return;

            Mod mod = Mod.SearchMod(ModListCatalog, installedMod);
            if (mod != null)
            {
                tabCtrlMain.SelectedIndex = 1;
                DownloadList.Add(mod);
                DownloadStart(mod);
                mod.Installed = WaitingEmoji;
                lstCatalogMods.SelectedItem = mod;
                lstCatalogMods.ScrollIntoView(mod);
            }
        }

        //---------------------------
        // ListView Drag & Drop
        //---------------------------

        private Point _startPoint;
        private bool _isDragging = false;
        private ListViewItem _draggedItem;
        private int _draggedIndex = -1;
        private Mod _draggedData;

        private void ListView_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (tabCtrlMain.SelectedIndex == 1 && priorityColumn == null) return;
            ObservableCollection<Mod> mods = tabCtrlMain.SelectedIndex == 0 ? ModListInstalled : ModListCatalog;

            _startPoint = e.GetPosition(null);

            // Find the ListViewItem that was clicked
            var item = FindAncestor<ListViewItem>((DependencyObject)e.OriginalSource);
            if (item != null)
            {
                _draggedItem = item;
                _draggedData = item.Content as Mod;
                _draggedIndex = mods.IndexOf(_draggedData);

                // Change cursor to indicate vertical movement
                var listView = FindAncestor<ListView>(_draggedItem);
                listView.Cursor = Cursors.SizeAll;
            }
        }

        private void ListView_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (tabCtrlMain.SelectedIndex == 1 && priorityColumn == null) return;
            if (e.LeftButton == MouseButtonState.Pressed && !_isDragging && _draggedItem != null)
            {
                Point position = e.GetPosition(null);

                if (Math.Abs(position.X - _startPoint.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(position.Y - _startPoint.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    StartDrag();
                }
            }
        }

        private void StartDrag()
        {
            if (tabCtrlMain.SelectedIndex == 1 && priorityColumn == null) return;
            if (_draggedItem != null && _draggedData != null)
            {
                _isDragging = true;

                // Capture mouse to continue receiving events even when outside the control
                var listView = FindAncestor<ListView>(_draggedItem);
                listView?.CaptureMouse();
            }
        }

        private void ListView_MouseMove(object sender, MouseEventArgs e)
        {
            if (tabCtrlMain.SelectedIndex == 1 && priorityColumn == null) return;
            ObservableCollection<Mod> mods = tabCtrlMain.SelectedIndex == 0 ? ModListInstalled : ModListCatalog;

            if (_isDragging && e.LeftButton == MouseButtonState.Pressed)
            {
                var listView = sender as ListView;
                Point position = e.GetPosition(listView);

                // Find which item we're hovering over
                var hitTest = VisualTreeHelper.HitTest(listView, position);
                if (hitTest != null)
                {
                    var targetItem = FindAncestor<ListViewItem>(hitTest.VisualHit);
                    if (targetItem != null && targetItem != _draggedItem)
                    {
                        var targetData = targetItem.Content as Mod;
                        if (targetData != null)
                        {
                            int newIndex = mods.IndexOf(targetData);
                            int currentIndex = mods.IndexOf(_draggedData);

                            if (newIndex >= 0 && currentIndex >= 0 && newIndex != currentIndex)
                            {
                                // Move the item in real-time
                                mods.Move(currentIndex, newIndex);
                            }
                        }
                    }
                }
            }
        }

        private void ListView_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            EndDrag(sender as ListView);
        }

        private void ListView_MouseLeave(object sender, MouseEventArgs e)
        {
            EndDrag(sender as ListView);
        }

        private void EndDrag(ListView listView)
        {
            if (tabCtrlMain.SelectedIndex == 1 && priorityColumn == null) return;
            ObservableCollection<Mod> mods = tabCtrlMain.SelectedIndex == 0 ? ModListInstalled : ModListCatalog;

            if (_isDragging)
            {
                _isDragging = false;

                // Release mouse capture
                listView?.ReleaseMouseCapture();

                // Clear drag state
                _draggedItem = null;
                _draggedData = null;
                _draggedIndex = -1;

                if (tabCtrlMain.SelectedIndex == 0)
                    UpdateInstalledPriorityValue();
                else
                {
                    UpdateCatalogPriorities();
                    SaveCatalogPriorities();
                }
            }

            // Restore cursor
            if (listView != null)
                listView.Cursor = Cursors.Arrow;
        }

        // Helper method to find ancestor of specific type
        private static T FindAncestor<T>(DependencyObject current) where T : DependencyObject
        {
            do
            {
                if (current is T)
                {
                    return (T)current;
                }
                current = VisualTreeHelper.GetParent(current);
            }
            while (current != null);
            return null;
        }

        //---------------------------

        private void OnClosing(Object sender, CancelEventArgs e)
        {
            if (DownloadList.Count > 0 || downloadingMod != null)
            {
                e.Cancel = true;
                // TODO language:
                MessageBox.Show($"If you close this window while downloads are on their way, they will be cancelled.", "Warning", MessageBoxButton.OK);
                return;
            }
            if (downloadCatalogClient != null && downloadCatalogClient.IsRunning)
                downloadCatalogClient.Cancel();
            UpdateBuildPanel.Dispose();
        }


        private void Uninstall()
        {
            List<Mod> toRemove = new List<Mod>();
            foreach (Mod mod in lstMods.SelectedItems)
            {
                if (TryUninstall(mod))
                    toRemove.Add(mod);
            }
            foreach (Mod mod in toRemove)
            {
                ModListInstalled.Remove(mod);
            }
            UpdateInstalledPriorityValue();
            UpdateCatalogInstallationState();
        }

        private Boolean TryUninstall(Mod mod)
        {
            if (mod == null)
                throw new ArgumentNullException(nameof(mod));

            String displayName = String.IsNullOrWhiteSpace(mod.Name) ? "<unnamed mod>" : mod.Name;
            String configuredPath = String.IsNullOrWhiteSpace(mod.InstallationPath)
                ? "<not specified>"
                : mod.InstallationPath;
            try
            {
                if (String.IsNullOrWhiteSpace(mod.InstallationPath))
                    throw new InvalidDataException("The mod does not define an installation path.");

                String installationDirectory = _modFileSystem.GetInstallationDirectory(mod.InstallationPath);
                if (!Directory.Exists(installationDirectory))
                    return true;

                MessageBoxResult confirmation = MessageBox.Show(
                    this,
                    $"The mod folder '{installationDirectory}' will be deleted.\nProceed?",
                    "Uninstall mod",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirmation != MessageBoxResult.Yes)
                    return false;

                _modFileSystem.DeleteInstallationDirectory(installationDirectory);
                return true;
            }
            catch (Exception exception)
            {
                _log.Error(exception, "Unable to uninstall mod. Mod: {ModName}, InstallationPath: {InstallationPath}", displayName, configuredPath);
                MessageBox.Show(
                    this,
                    ModUninstallFailureMessageBuilder.Build(displayName, configuredPath, exception),
                    "Mod uninstall failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return false;
            }
        }

        private void OnModListSelect(Object sender, RoutedEventArgs e)
        {
            ListView lv = sender as ListView;
            if (lv == lstMods || lv == lstCatalogMods)
                UpdateModDetails((Mod)lv.SelectedItem);
            else if (sender == tabCtrlMain && tabCtrlMain.SelectedIndex == 0)
            {
                RefreshMyModsIconColumnWidth();
                UpdateModDetails((Mod)lstMods.SelectedItem);
            }
            else if (sender == tabCtrlMain && tabCtrlMain.SelectedIndex == 1)
                UpdateModDetails((Mod)lstCatalogMods.SelectedItem);

            Boolean canDownload = false;
            foreach (Mod mod in lstCatalogMods.SelectedItems)
                if (!String.IsNullOrEmpty(mod.DownloadUrl))
                    canDownload = true;
            if (canDownload)
            {
                btnDownload.IsEnabled = true;
            }
            else
            {
                btnDownload.IsEnabled = false;
            }
            btnDebugMod.IsEnabled = lstMods.SelectedItems.Count == 1;
        }

        private void OnClickDebugMod(Object sender, RoutedEventArgs e)
        {
            Mod mod = lstMods.SelectedItem as Mod;
            if (mod == null)
                return;

            String displayName = String.IsNullOrWhiteSpace(mod.Name) ? "<unnamed mod>" : mod.Name;
            try
            {
                if (String.IsNullOrWhiteSpace(mod.InstallationPath))
                    throw new InvalidDataException("The mod does not define an installation path.");

                String installationDirectory = _modFileSystem.GetInstallationDirectory(mod.InstallationPath);
                ModValidationService service = new ModValidationService(new IModFileValidator[] { new D3D9ShaderValidator(() => SystemD3DShaderAssembler.Instance) });
                ModFixService fixService = new ModFixService(new IModFileFixer[] { new D3D9X5213AddFixer(), new D3D9X5213MultiplyFixer() });
                ModValidationWindow window = new ModValidationWindow(installationDirectory, displayName, service, fixService) { Owner = this };
                window.ShowDialog();
            }
            catch (Exception exception)
            {
                _log.Error(exception, "Unable to validate mod. Mod: {ModName}, InstallationPath: {InstallationPath}", displayName, mod.InstallationPath);
                MessageBox.Show(this, exception.Message, "Mod validation failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        private void OnModListDoubleClick(Object sender, RoutedEventArgs e)
        {
        }

        private void OnCatalogListDoubleClick(Object sender, RoutedEventArgs e)
        {
            OnClickDownload(sender, e);
        }

        private void InstalledMods_ControllerActivated(Object sender, RoutedEventArgs e)
        {
            if (lstMods.SelectedItem is not Mod mod)
                return;

            mod.IsActive = !mod.IsActive;
            ApplyModActivation(mod);
            lstMods.Items.Refresh();
            e.Handled = true;
        }

        private void CatalogMods_ControllerActivated(Object sender, RoutedEventArgs e)
        {
            OnClickDownload(sender, e);
            e.Handled = true;
        }

        private void OnClickUninstall(Object sender, RoutedEventArgs e)
        {
            Uninstall();
        }

        private void OnClickReorganize(Object sender, RoutedEventArgs e)
        {
            OrderInstalledByModsPriority();
        }

        public void OrderInstalledByModsPriority()
        {
            foreach (Mod mod in ModListInstalled)
            {
                if (mod == null || mod.Name == null)
                    continue;
                foreach (Mod catalog_mod in ModListCatalog)
                {
                    if (catalog_mod == null || catalog_mod.Name == null)
                        continue;
                    if (mod.Name == catalog_mod.Name)
                    {
                        mod.Priority = catalog_mod.Priority;
                    }
                }
            }
            List<Mod> orderedMods = ModListInstalled.OrderByDescending(mod => mod.Priority).ToList();
            ModListInstalled.Clear();
            foreach (Mod mod in orderedMods)
                ModListInstalled.Add(mod);

            UpdateInstalledPriorityValue();
        }

        private void OnClickMoveUp(Object sender, RoutedEventArgs e)
        {
            if (lstMods.SelectedIndex > 0)
            {
                Int32 sel = lstMods.SelectedIndex;
                Mod i1 = ModListInstalled[sel];
                Mod i2 = ModListInstalled[sel - 1];
                ModListInstalled.Remove(i1);
                ModListInstalled.Remove(i2);
                ModListInstalled.Insert(sel - 1, i1);
                ModListInstalled.Insert(sel, i2);
                lstMods.SelectedItem = i1;
                UpdateInstalledPriorityValue();
            }
        }
        private void OnClickSendTop(Object sender, RoutedEventArgs e)
        {
            if (lstMods.SelectedIndex > 0)
            {
                Mod i1 = ModListInstalled[lstMods.SelectedIndex];
                ModListInstalled.Remove(i1);
                ModListInstalled.Insert(0, i1);
                lstMods.SelectedItem = i1;
                UpdateInstalledPriorityValue();
            }
        }
        private void OnClickMoveDown(Object sender, RoutedEventArgs e)
        {
            if (lstMods.SelectedIndex >= 0 && lstMods.SelectedIndex + 1 < lstMods.Items.Count)
            {
                Int32 sel = lstMods.SelectedIndex;
                Mod i1 = ModListInstalled[sel];
                Mod i2 = ModListInstalled[sel + 1];
                ModListInstalled.Remove(i1);
                ModListInstalled.Remove(i2);
                ModListInstalled.Insert(sel, i2);
                ModListInstalled.Insert(sel + 1, i1);
                lstMods.SelectedItem = i1;
                UpdateInstalledPriorityValue();
            }
        }
        private void OnClickSendBottom(Object sender, RoutedEventArgs e)
        {
            if (lstMods.SelectedIndex >= 0 && lstMods.SelectedIndex + 1 < lstMods.Items.Count)
            {
                Mod i1 = ModListInstalled[lstMods.SelectedIndex];
                ModListInstalled.Remove(i1);
                ModListInstalled.Insert(ModListInstalled.Count, i1);
                lstMods.SelectedItem = i1;
                UpdateInstalledPriorityValue();
            }
        }
        private void OnClickDownload(Object sender, RoutedEventArgs e)
        {
            foreach (Mod mod in lstCatalogMods.SelectedItems)
            {
                if (DownloadList.Contains(mod) || String.IsNullOrEmpty(mod.DownloadUrl))
                    return;
                if (!String.IsNullOrEmpty(mod.MinimumMemoriaVersion))
                {
                    /*
                    String memoriaVersion = ((MainWindow)this.Owner).MemoriaAssemblyCompileDate.ToString("yyyy-MM-dd");
                    DateTime tempDate;
                    Boolean isDate1Valid = DateTime.TryParseExact(memoriaVersion, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out tempDate);
                    Boolean isDate2Valid = DateTime.TryParseExact(mod.MinimumMemoriaVersion, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out tempDate);
                    if (isDate1Valid && isDate2Valid)
                    {
                        if (!IsDate1EqualOrMoreRecent(memoriaVersion, mod.MinimumMemoriaVersion))
                        {
                            MessageBox.Show($"The mod \"{mod.Name}\" requires Memoria v{mod.MinimumMemoriaVersion} or above to work correctly.\n\nPlease update Memoria to the latest version.", "Warning", MessageBoxButtons.OK);
                        }
                    }
                    */
                }
                DownloadList.Add(mod);
                DownloadStart(mod);
                mod.Installed = WaitingEmoji;
            }
            lstCatalogMods.Items.Refresh();
            CheckOutdatedAndIncompatibleMods();
        }

        private GridViewColumn priorityColumn = null;

        private void LstCatalogMods_SizeChanged(Object sender, SizeChangedEventArgs e)
        {
            AutoSizeCatalogColumns();
        }

        private void AutoSizeCatalogColumns()
        {
            if (!(lstCatalogMods.View is GridView))
                return;

            Double viewportWidth = lstCatalogMods.ActualWidth - SystemParameters.VerticalScrollBarWidth - 18;
            if (viewportWidth <= 0)
                return;

            Double installedWidth = 60;
            Double priorityWidth = priorityColumn != null ? priorityColumn.Width : 0;
            Double availableWidth = viewportWidth - installedWidth - priorityWidth;
            if (availableWidth <= 0)
                return;

            Double minName = 140;
            Double minCategory = 110;
            Double minAuthor = 130;
            Double minReleaseDate = 120;
            Double minTotal = minName + minCategory + minAuthor + minReleaseDate;

            if (availableWidth <= minTotal)
            {
                Double scale = availableWidth / minTotal;
                colCatalogName.Width = minName * scale;
                colCatalogCategory.Width = minCategory * scale;
                colCatalogAuthor.Width = minAuthor * scale;
                colCatalogReleaseDate.Width = minReleaseDate * scale;
            }
            else
            {
                Double extra = availableWidth - minTotal;
                Double totalWeight = 12;
                colCatalogName.Width = minName + extra * 4 / totalWeight;
                colCatalogCategory.Width = minCategory + extra * 2.5 / totalWeight;
                colCatalogAuthor.Width = minAuthor + extra * 3 / totalWeight;
                colCatalogReleaseDate.Width = minReleaseDate + extra * 2.5 / totalWeight;
            }

            colCatalogInstalled.Width = installedWidth;
        }

        private void OnClickPriority(Object sender, RoutedEventArgs e)
        {
            if (priorityColumn != null) return;

            GridView gridView = lstCatalogMods.View as GridView;

            priorityColumn = new GridViewColumn();
            priorityColumn.Header = "";
            priorityColumn.DisplayMemberBinding = new Binding("Priority");

            // Insert at index 0 to make it the first column
            gridView.Columns.Insert(0, priorityColumn);

            priorityColumn.Width = Double.NaN;
            lstCatalogMods.UpdateLayout();
            priorityColumn.Width = priorityColumn.ActualWidth;

            var sortedMods = ModListCatalog.OrderByDescending((mod) => mod.Priority).ToList();
            ModListCatalog.Clear();
            foreach (var mod in sortedMods)
            {
                ModListCatalog.Add(mod);
                if (mod.Priority == 1)
                {
                    Mod separator = new Mod();
                    separator.Name = "---------------------------";
                    ModListCatalog.Add(separator);
                }
            }
            UpdateCatalogPriorities();
            AutoSizeCatalogColumns();
        }

        private void UpdateCatalogPriorities()
        {
            Int32 count;
            for (count = 0; count < ModListCatalog.Count; count++)
            {
                if (ModListCatalog[count].Name == "---------------------------")
                    break;
            }
            for (Int32 i = 0; i < ModListCatalog.Count; i++)
            {
                ModListCatalog[i].Priority = count--;
            }
            CollectionViewSource.GetDefaultView(lstCatalogMods.ItemsSource).Refresh();
        }

        private void SaveCatalogPriorities()
        {
            String catalog = File.ReadAllText(CATALOG_PATH); ;
            Dictionary<String, Int32> priorities = new Dictionary<String, Int32>();

            foreach (Mod mod in ModListCatalog)
            {
                String search1 = @"(<Name>" + Regex.Escape(mod.Name) + @"((?!<\/Mod>).)*<\/Version>\s*<Priority>)((?!<\/Priority>).)*";
                String search2 = @"(<Name>" + Regex.Escape(mod.Name) + @"((?!<\/Mod>).)*<\/Version>)(?!\s*<Priority>)";
                Match m = Regex.Match(catalog, search2, RegexOptions.Singleline);
                catalog = Regex.Replace(catalog, search1, "${1}" + mod.Priority, RegexOptions.Singleline);
                catalog = Regex.Replace(catalog, search2, $"$1\r\n\t<Priority>{mod.Priority}</Priority>", RegexOptions.Singleline);
            }

            File.WriteAllText(CATALOG_PATH, catalog);
        }

        public static bool IsDate1EqualOrMoreRecent(string date1, string date2)
        {
            string format = "yyyy-MM-dd";
            DateTime dateTime1 = DateTime.ParseExact(date1, format, CultureInfo.InvariantCulture);
            DateTime dateTime2 = DateTime.ParseExact(date2, format, CultureInfo.InvariantCulture);
            return dateTime1 >= dateTime2;
        }

        private void OnClickCancelAll(Object sender, RoutedEventArgs e)
        {
            if (downloadClient != null)
                downloadClient.Cancel();
            ExtractionCancellationToken.Cancel();
            DownloadList.Clear();
            UpdateCatalogInstallationState();
        }
        private void OnClickWebsite(Object sender, RoutedEventArgs e)
        {
            if (!String.IsNullOrEmpty(currentMod.Website))
                Process.Start(currentMod.Website);
        }
        private void OnClickDescription(Object sender, RoutedEventArgs e)
        {
            MainWindowGrid.Children.Add(new Window_ModDescription(currentMod));
        }

        private void OnClickCatalogHeader(Object sender, EventArgs e)
        {
            MethodInfo[] accessors = null;
            if (sender == colCatalogName.Header)
                accessors = typeof(Mod).GetProperty("Name")?.GetAccessors();
            else if (sender == colCatalogAuthor.Header)
                accessors = typeof(Mod).GetProperty("Author")?.GetAccessors();
            else if (sender == colCatalogCategory.Header)
                accessors = typeof(Mod).GetProperty("Category")?.GetAccessors();
            else if (sender == colCatalogReleaseDate.Header)
                accessors = typeof(Mod).GetProperty("ReleaseDate")?.GetAccessors();
            else if (sender == colCatalogInstalled.Header)
                accessors = typeof(Mod).GetProperty("Installed")?.GetAccessors();
            if (accessors != null)
            {
                Boolean ascending = sender != ascendingSortedColumn;
                ascendingSortedColumn = ascending ? sender : null;
                if (accessors.Length > 0 && accessors[0].ReturnType != typeof(void))
                    SortCatalog(accessors[0], ascending);
                else if (accessors.Length > 1 && accessors[1].ReturnType != typeof(void))
                    SortCatalog(accessors[1], ascending);
            }
        }

        private void OnClickActiveHeader(Object sender, EventArgs e)
        {
            MethodInfo[] accessors = null;
            if (sender == colMyModsActive.Header)
                accessors = typeof(Mod).GetProperty("IsActive")?.GetAccessors();
            if (accessors != null && (Mod)ModListInstalled[0] != null)
            {
                Boolean isFirstModActive = ModListInstalled[0].IsActive;
                foreach (Mod mod in ModListInstalled)
                {
                    mod.IsActive = !isFirstModActive;
                    if (mod.IsActive)
                        mod.TryApplyPreset();
                }
                lstMods.Items.Refresh();
            }
            CheckOutdatedAndIncompatibleMods();
        }

        private void OnPreviewFileDownloaded(Object sender, EventArgs e)
        {
            if (PreviewModImage.Source == sender)
                return;
        }

        private void DownloadStart(Mod mod)
        {
            if (downloadingMod != null)
                return;
            if (ExtractionCancellationToken.IsCancellationRequested)
                ResetExtractionCancellationToken();

            ModDownloadPlan plan;
            Uri downloadUri;
            try
            {
                plan = new ModDownloadPlan(_modFileSystem, mod.Name, mod.InstallationPath, mod.DownloadFormat);
                downloadUri = new Uri(mod.DownloadUrl, UriKind.Absolute);
                FileDownloader.ValidateSource(downloadUri);
                plan.PrepareDownloadDirectory();
            }
            catch (Exception exception)
            {
                DownloadList.Remove(mod);
                MessageBox.Show(
                    $"The mod '{mod.Name}' has an invalid download or installation configuration.\n\n{exception.Message}",
                    "Cannot download mod",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                return;
            }

            downloadingMod = mod;
            downloadBytesTime = DateTime.Now;
            downloadClient = new DownloadFileOperation();
            downloadClient.ProgressChanged += (_, args) => DownloadLoop(mod, args);
            downloadClient.Completed += (_, args) => DownloadEnd(args, mod, plan);
            downloadClient.StartInDirectory(downloadUri, plan.DownloadDirectory);
            SetDownloadPanelVisible(true);
        }

        private void SetDownloadPanelVisible(Boolean visible)
        {
            Double height = visible ? 100.0 : 0.0;
            Visibility visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            lstDownloads.MinHeight = height;
            lstDownloads.Height = height;
            lstDownloads.Visibility = visibility;
            btnCancelStackpanel.Height = height;
            btnCancelStackpanel.Visibility = visibility;
        }
        private void DownloadLoop(Mod mod, FileDownloadProgressEventArgs e)
        {
            Dispatcher.BeginInvoke((MethodInvoker)delegate
            {
                if (!ReferenceEquals(downloadingMod, mod))
                    return;

                Double timeSpan = (DateTime.Now - downloadBytesTime).TotalSeconds;
                if (timeSpan <= 0.0)
                    timeSpan = 0.1;
                mod.PercentComplete = e.Progress.Percentage;
                Int64 dlSpeed = (Int64)(e.Progress.BytesReceived / 1024.0 / timeSpan);
                String measurement = (String)Lang.Res["Measurement.KByteAbbr"];
                if (dlSpeed > 1024)
                {
                    dlSpeed /= 1024;
                    measurement = (String)Lang.Res["Measurement.MByteAbbr"];
                }

                mod.DownloadSpeed = $"{dlSpeed} {measurement}/{(String)Lang.Res["Measurement.SecondAbbr"]}";
                if (e.Progress.BytesReceived > 0 && e.Progress.TotalBytes > 0)
                    mod.RemainingTime = $"{TimeSpan.FromSeconds(Math.Round((e.Progress.TotalBytes - e.Progress.BytesReceived) * timeSpan / e.Progress.BytesReceived)):g}";
                else
                    mod.RemainingTime = "";
                lstDownloads.Items.Refresh();
            });
        }

        private ModArchiveRoot FindModRoot(String archivePath) =>
            _modArchiveInspector.FindModRoot(archivePath, GetKnownModRootNames());

        private String[] GetKnownModRootNames() => ModListCatalog
            .Select(static mod => mod.InstallationPath)
            .Where(static installationPath => !String.IsNullOrWhiteSpace(installationPath))
            .ToArray();

        private async Task InstallCatalogModFromArchive(
            String archivePath,
            Mod catalogMod,
            ModDownloadPlan plan,
            Action<Int32> progressCallback)
        {
            if (catalogMod == null)
                throw new ArgumentNullException(nameof(catalogMod));
            if (plan == null)
                throw new ArgumentNullException(nameof(plan));

            String[] knownRootNames = GetKnownModRootNames();
            ExtractedModArchive extractedMod = await ExtractCatalogModArchive(
                archivePath,
                plan.InstallationPath,
                knownRootNames,
                progressCallback);

            await CommitExtractedModArchive(extractedMod, plan.InstallationDirectory);
            _modDescriptionFile.EnsureExists(
                plan.InstallationDirectory,
                Mod.DESCRIPTION_FILE,
                catalogMod.GenerateDescription);
        }

        private async Task<Mod> InstallDroppedModFromArchive(
            String archivePath,
            Action<Int32> progressCallback)
        {
            String[] knownRootNames = GetKnownModRootNames();
            ExtractedModArchive extractedMod = await ExtractDroppedModArchive(
                archivePath,
                knownRootNames,
                progressCallback);
            Mod modInfo = extractedMod.Mod;
            String installationDirectory = _modFileSystem.GetInstallationDirectory(modInfo.InstallationPath);
            Mod catalogMod = Mod.SearchMod(ModListCatalog, modInfo);
            if (!extractedMod.HasDescriptionFile)
                catalogMod?.GenerateDescription(extractedMod.DirectoryPath);

            if (Directory.Exists(installationDirectory))
            {
                MessageBoxResult overwrite = MessageBox.Show(
                    this,
                    $"The mod folder '{modInfo.InstallationPath}' already exists.\nWould you like to overwrite it?",
                    "Overwrite mod?",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (overwrite == MessageBoxResult.No)
                {
                    _modFileSystem.DeleteExtractionDirectory();
                    throw new TaskCanceledException();
                }
            }

            await CommitExtractedModArchive(extractedMod, installationDirectory);
            return modInfo;
        }

        private Task CommitExtractedModArchive(
            ExtractedModArchive extractedMod,
            String installationDirectory)
        {
            if (extractedMod == null)
                throw new ArgumentNullException(nameof(extractedMod));
            if (String.IsNullOrWhiteSpace(installationDirectory))
                throw new ArgumentException("The installation directory cannot be empty or whitespace.", nameof(installationDirectory));

            return Task.Run(() =>
            {
                _modFileSystem.ReplaceInstallationDirectory(extractedMod.DirectoryPath, installationDirectory);
                _modFileSystem.DeleteExtractionDirectory();
            });
        }

        private Task<ExtractedModArchive> ExtractCatalogModArchive(
            String archivePath,
            String preferredRootName,
            IReadOnlyCollection<String> knownRootNames,
            Action<Int32> progressCallback)
        {
            ValidateArchiveExtractionArguments(archivePath, knownRootNames, progressCallback);
            if (String.IsNullOrWhiteSpace(preferredRootName))
                throw new ArgumentException("The preferred mod root cannot be empty or whitespace.", nameof(preferredRootName));

            return Task.Run(() =>
            {
                ModArchiveRoot root = _modArchiveInspector.FindModRoot(
                    archivePath,
                    preferredRootName,
                    knownRootNames);
                return ExtractModArchive(archivePath, root, progressCallback);
            });
        }

        private Task<ExtractedModArchive> ExtractDroppedModArchive(
            String archivePath,
            IReadOnlyCollection<String> knownRootNames,
            Action<Int32> progressCallback)
        {
            ValidateArchiveExtractionArguments(archivePath, knownRootNames, progressCallback);

            return Task.Run(() =>
            {
                ModArchiveRoot root = _modArchiveInspector.FindModRoot(archivePath, knownRootNames);
                return ExtractModArchive(archivePath, root, progressCallback);
            });
        }

        private ExtractedModArchive ExtractModArchive(
            String archivePath,
            ModArchiveRoot root,
            Action<Int32> progressCallback)
        {
            String extractPath = _modFileSystem.ExtractionDirectory;
            _modFileSystem.ResetExtractionDirectory();
            try
            {
                _archiveExtractor.Extract(archivePath, extractPath, ExtractionCancellationToken.Token, progressCallback);
            }
            catch (OperationCanceledException) when (ExtractionCancellationToken.IsCancellationRequested)
            {
                HandleExtractionCancellation();
            }
            if (ExtractionCancellationToken.IsCancellationRequested)
                HandleExtractionCancellation();

            String modPath = _modFileSystem.GetExtractedModDirectory(root);
            String descriptionPath = _modFileSystem.GetDescriptionFile(modPath, Mod.DESCRIPTION_FILE);
            Boolean hasDescriptionFile = File.Exists(descriptionPath);
            Mod modInfo;
            if (hasDescriptionFile)
            {
                using (Stream input = File.OpenRead(descriptionPath))
                using (StreamReader reader = new StreamReader(input))
                    modInfo = new Mod(reader);
            }
            else
            {
                modInfo = new Mod(modPath);
            }

            if (String.IsNullOrWhiteSpace(modInfo.InstallationPath))
                modInfo.InstallationPath = ModInstallationNameResolver.Resolve(archivePath, root);

            return new ExtractedModArchive(modInfo, modPath, hasDescriptionFile);
        }

        private static void ValidateArchiveExtractionArguments(
            String archivePath,
            IReadOnlyCollection<String> knownRootNames,
            Action<Int32> progressCallback)
        {
            if (String.IsNullOrWhiteSpace(archivePath))
                throw new ArgumentException("The archive path cannot be empty or whitespace.", nameof(archivePath));
            if (knownRootNames == null)
                throw new ArgumentNullException(nameof(knownRootNames));
            if (progressCallback == null)
                throw new ArgumentNullException(nameof(progressCallback));
        }

        private void HandleExtractionCancellation()
        {
            ResetExtractionCancellationToken();
            _modFileSystem.DeleteExtractionDirectory();
            throw new TaskCanceledException();
        }

        private void ResetExtractionCancellationToken()
        {
            CancellationTokenSource previous = ExtractionCancellationToken;
            ExtractionCancellationToken = new CancellationTokenSource();
            previous.Dispose();
        }

        private void DownloadEnd(DownloadCompletedEventArgs e, Mod mod, ModDownloadPlan plan)
        {
            if (e.IsCancelled || e.IsFailed)
            {
                Dispatcher.BeginInvoke((MethodInvoker)delegate
                {
                    if (e.IsFailed)
                    {
                        MessageBox.Show(
                            this,
                            e.GetError().Message,
                            "Download failed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    }

                    DownloadList.Remove(mod);
                    if (ReferenceEquals(downloadingMod, mod))
                        downloadingMod = null;
                    if (DownloadList.Count > 0)
                        DownloadStart(DownloadList[0]);
                    else
                    {
                        SetDownloadPanelVisible(false);
                    }
                    UpdateCatalogInstallationState();
                });
                return;
            }

            Dispatcher.BeginInvoke((MethodInvoker)async delegate
            {
                DownloadedFile downloadedFile = e.GetDownloadedFile();
                String path = downloadedFile.FullPath;
                if (plan.Format.PackageType == ModPackageType.Archive)
                {
                    try
                    {
                        plan.Validate(downloadedFile);

                        mod.PercentComplete = 0;
                        mod.DownloadSpeed = $"{WaitingEmoji} {(String)Lang.Res["ModEditor.Extracting"]}";
                        mod.RemainingTime = "";
                        lstDownloads.Items.Refresh();
                        String dots = "";
                        await InstallCatalogModFromArchive(
                            downloadedFile.FullPath,
                            mod,
                            plan,
                            (progress) =>
                        {
                            Dispatcher.BeginInvoke(() =>
                            {
                                if (!ReferenceEquals(downloadingMod, mod))
                                    return;

                                mod.RemainingTime = dots = dots == "..." ? "" : dots + ".";
                                mod.PercentComplete = progress;
                                mod.DownloadSpeed = $"{WaitingEmoji} {(String)Lang.Res["ModEditor.Extracting"]}";
                                lstDownloads.Items.Refresh();
                            });
                        });

                        await StoreCurrentArchiveUpdateIdentityAsync(mod);

                        DeleteDownloadedArchive(mod.Name, downloadedFile.FullPath);
                    }
                    catch (TaskCanceledException) { }
                    catch (Exception err)
                    {
                        ShowModArchiveInstallationFailure(mod.Name, downloadedFile.FullPath, err);
                    }

                }
                else
                {
                    try
                    {
                        plan.Validate(downloadedFile);
                        Boolean proceedNext = true;
                        String modInstallPath = plan.InstallationDirectory;
                        if (Directory.Exists(modInstallPath))
                        {
                            // TODO language:
                            if (MessageBox.Show($"The current version of the mod folder, {modInstallPath}, will be deleted before moving the new version.\nProceed?", "Updating", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                            {
                                _modFileSystem.DeleteInstallationDirectory(modInstallPath);
                            }
                            else
                            {
                                Process.Start(Path.GetFullPath(Path.GetDirectoryName(path)));
                                proceedNext = false;
                            }
                        }
                        if (proceedNext)
                        {
                            _singleFileModInstaller.Install(downloadedFile, plan, Mod.MOD_CONTENT_FILE);
                            mod.GenerateDescription(modInstallPath);
                            await StoreCurrentArchiveUpdateIdentityAsync(mod);
                        }
                    }
                    catch (Exception err)
                    {
                        // TODO language:
                        MessageBox.Show($"Error while installing the mod {path} (SingleFileWithPath)\n\n{err.Message}", "Error", MessageBoxButton.OK);
                    }
                }
                try
                {
                    DownloadList.Remove(mod);
                    if (ReferenceEquals(downloadingMod, mod))
                        downloadingMod = null;
                    if (DownloadList.Count > 0)
                        DownloadStart(DownloadList[0]);
                    else
                    {
                        SetDownloadPanelVisible(false);
                    }
                    UpdateModListInstalled();
                    CheckForValidModFolder();
                    UpdateCatalogInstallationState();
                    await CheckAllModUpdatesAsync();
                }
                catch (Exception err)
                {
                    // TODO language:
                    MessageBox.Show($"Error while activating the mod {path}\n\n{err.Message}", "Error", MessageBoxButton.OK);
                }
            });
        }

        private void ShowArchiveInstallationFailure(String archivePath, Exception exception)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => ShowArchiveInstallationFailure(archivePath, exception));
                return;
            }

            ShowArchiveFailureMessage(ArchiveFailureMessageBuilder.Build(archivePath, exception));
        }

        private void ShowModArchiveInstallationFailure(String modName, String archivePath, Exception exception)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => ShowModArchiveInstallationFailure(modName, archivePath, exception));
                return;
            }

            ShowArchiveFailureMessage(ArchiveFailureMessageBuilder.BuildForMod(modName, archivePath, exception));
        }

        private void ShowArchiveFailureMessage(String message) =>
            MessageBox.Show(this, message, "Mod archive installation failed", MessageBoxButton.OK, MessageBoxImage.Error);

        private void DeleteDownloadedArchive(String modName, String archivePath)
        {
            try
            {
                _modFileSystem.DeleteDownloadedFile(archivePath);
            }
            catch (Exception exception)
            {
                _log.Error(exception, "Unable to delete downloaded mod archive. Mod: {ModName}, Archive: {ArchivePath}", modName, archivePath);
                MessageBox.Show(
                    this,
                    ArchiveFailureMessageBuilder.BuildCleanupFailureForMod(modName, archivePath, exception),
                    "Temporary archive cleanup failed",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void DownloadCatalogEnd(Object sender, DownloadCompletedEventArgs e)
        {
            if (e.IsCancelled || e.IsFailed)
            {
                if (File.Exists(CATALOG_PATH + ".tmp"))
                    File.Delete(CATALOG_PATH + ".tmp");
                return;
            }
            Dispatcher.BeginInvoke((MethodInvoker)async delegate
            {
                if (File.Exists(CATALOG_PATH))
                    File.Delete(CATALOG_PATH);

                File.Move(CATALOG_PATH + ".tmp", CATALOG_PATH);
                ReadCatalog();
                await CheckAllModUpdatesAsync();
            });
        }

        private void UpdateCatalog()
        {
            if (File.Exists(CATALOG_PATH))
            {
                FileInfo fi = new FileInfo(CATALOG_PATH);
                if (fi.IsReadOnly) // Local testing of catalog: put it as read-only
                {
                    ReadCatalog();
                    return;
                }
            }
            ModListCatalog.Clear();
            ReadCatalog();
            downloadCatalogClient = new DownloadFileOperation();
            downloadCatalogClient.Completed += DownloadCatalogEnd;
            downloadCatalogClient.Start(MemoriaCatalogEndpoints.Default, CATALOG_PATH + ".tmp");
        }

        private void ReadCatalog()
        {
            if (!File.Exists(CATALOG_PATH))
                return;
            try
            {
                ModListCatalog.Clear();
                using (Stream input = File.OpenRead(CATALOG_PATH))
                using (StreamReader reader = new StreamReader(input))
                    Mod.LoadModDescriptions(reader, ModListCatalog);

                // Preserve existing behavior for highlighting recently released and not yet installed mods.
                CalculateNewModStatus();

                UpdateCatalogInstallationState();
                ModListCatalog = new ObservableCollection<Mod>(ModListCatalog
                    .OrderBy(mod => mod.Category == null)
                    .ThenBy(mod => mod.Category)
                    .ThenBy(mod => mod.Name == null)
                    .ThenBy(mod => mod.Name)
                    .ThenByDescending(mod => mod.ReleaseDate == null)
                    .ThenByDescending(mod => mod.ReleaseDate));
                InitializeCatalogListView();
                ascendingSortedColumn = null;
                AutoSizeCatalogColumns();
            }
            catch (Exception err)
            {
                MessageBox.Show(err.Message, "Error", MessageBoxButton.OK);
            }
        }

        private void CalculateNewModStatus()
        {
            DateTime daysAgoFromNow = DateTime.Now.AddDays(-14);

            foreach (Mod mod in ModListCatalog)
            {
                if (mod == null || String.IsNullOrEmpty(mod.ReleaseDate))
                {
                    mod.IsNew = false;
                    continue;
                }

                if (DateTime.TryParseExact(mod.ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime releaseDate))
                    mod.IsNew = releaseDate >= daysAgoFromNow;
                else
                    mod.IsNew = false;
            }
        }

        public void UpdateModListInstalled()
        {
            Boolean hasChanged = false;

            // Priorities
            String str = IniFile.MemoriaIni.GetSetting("Mod", "Priorities");
            str = str.Trim().Trim('"');
            String[] iniModPriorityList = Regex.Split(str, @""",\s*""");

            List<Mod> newMods = new List<Mod>();

            foreach (String dir in Directory.EnumerateDirectories("."))
            {
                if (File.Exists(dir + "/" + Mod.DESCRIPTION_FILE))
                {
                    Mod updatedMod = new Mod(dir);
                    Mod previousMod = Mod.SearchMod(ModListInstalled, updatedMod);
                    if (previousMod == null)
                    {
                        Mod modCatalog = Mod.SearchMod(ModListCatalog, updatedMod);
                        if (modCatalog != null) updatedMod.Priority = modCatalog.Priority;

                        ModListInstalled.Add(updatedMod);
                        hasChanged = true;

                        // Activate newly installed mod
                        if (!iniModPriorityList.Contains(updatedMod.InstallationPath))
                        {
                            newMods.Add(updatedMod);
                            updatedMod.IsActive = true;
                            foreach (Mod submod in updatedMod.SubMod)
                                submod.IsActive = submod.IsDefault;
                            updatedMod.TryApplyPreset();
                        }
                    }
                    else if ((updatedMod.CurrentVersion != null && previousMod.CurrentVersion == null) || (previousMod.CurrentVersion != null && updatedMod.CurrentVersion != null && previousMod.CurrentVersion < updatedMod.CurrentVersion))
                    {
                        foreach (Mod subMod in updatedMod.SubMod)
                        {
                            Mod previousSub = Mod.SearchWithPath(previousMod.SubMod, subMod.InstallationPath);
                            if (previousSub != null)
                                subMod.IsActive = previousSub.IsActive;
                        }
                        Int32 index = ModListInstalled.IndexOf(previousMod);
                        ModListInstalled.RemoveAt(index);
                        ModListInstalled.Insert(index, updatedMod);
                        updatedMod.IsActive = previousMod.IsActive;
                        updatedMod.Priority = previousMod.Priority;

                        hasChanged = true;
                    }
                }
            }
            UpdateInstalledPriorityValue();

            // Sort new mods
            foreach (Mod mod in newMods)
            {
                Int32 at;
                for (at = 0; at < ModListInstalled.Count; at++)
                {
                    if (ModListInstalled[at].Priority < mod.Priority)
                        break;
                }
                if (at >= ModListInstalled.Count) at = ModListInstalled.Count - 1;
                Int32 index = ModListInstalled.IndexOf(mod);
                if (at != index) ModListInstalled.Move(index, at);
            }

            if (hasChanged)
                UpdateModSettings();
        }

        private static Color currentColor;
        private static String currentImage;

        public void UpdateLauncherTheme()
        {
            Color color = DefaultAccentColor;
            String image = DefaultBackgroundImage;
            foreach (var mod in ModListInstalled)
            {
                if (!mod.IsActive) continue;

                if (FindTheme(mod, ref image, ref color)) break;

                Boolean found = false;
                foreach (Mod submod in mod.SubMod)
                {
                    if (!submod.IsActive) continue;
                    if (FindTheme(submod, ref image, ref color))
                    {
                        found = true;
                        break;
                    }
                }
                if (found) break;
            }
            if (color != currentColor)
            {
                SetAccentColor(color);
                currentColor = color;
            }
            if (image != currentImage)
            {
                try
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(image, UriKind.Absolute);
                    bitmap.EndInit();
                    Launcher.Source = bitmap;
                }
                catch { }
                currentImage = image;
            }
        }

        private bool FindTheme(Mod mod, ref String image, ref Color color)
        {
            Boolean found = false;
            if (mod.LauncherBackground != null)
            {
                String newImage = $"{Directory.GetCurrentDirectory()}\\{(mod.ParentMod != null ? mod.ParentMod.InstallationPath : mod.FullInstallationPath)}\\{mod.LauncherBackground}";
                if (File.Exists(newImage))
                {
                    image = newImage;
                    found = true;
                }
            }

            if (mod.LauncherColor != null)
            {
                String newcolor = $"#CC{mod.LauncherColor.Replace("#", "")}";
                try
                {
                    color = (Color)ColorConverter.ConvertFromString(newcolor);
                    found = true;
                }
                catch { }
            }
            return found;
        }

        private Boolean GenerateAutomaticDescriptionFile(String folderName)
        {
            if (!Directory.Exists(folderName) || File.Exists(folderName + "/" + Mod.DESCRIPTION_FILE))
                return false;
            Mod catalogVersion = Mod.SearchWithPath(ModListCatalog, folderName);
            if (catalogVersion != null)
            {
                catalogVersion.GenerateDescription(folderName);
                return true;
            }

            String name = folderName;
            String author = "";
            String category = "";
            String description = "";

            File.WriteAllText(folderName + "/" + Mod.DESCRIPTION_FILE,
                "<Mod>\n" +
                "    <Name>" + (name ?? folderName) + "</Name>\n" +
                "    <Author>" + (author ?? "Unknown") + "</Author>\n" +
                "    <InstallationPath>" + folderName + "</InstallationPath>\n" +
                "    <Category>" + (category ?? "Unknown") + "</Category>\n" +
                "    <Description>" + (description ?? "") + "</Description>\n" +
                "</Mod>");
            return true;
        }

        private void CheckForValidModFolder()
        {
            foreach (String dir in Directory.EnumerateDirectories("."))
            {
                String shortName = dir.Substring(2);
                if (shortName != "x64" && shortName != "x86" && Mod.LooksLikeAModFolder(shortName))
                    GenerateAutomaticDescriptionFile(shortName);
            }
        }

        private void UpdateModDetails(Mod mod)
        {
            if (mod != null && mod == currentMod) return;
            currentMod = mod;

            if (mod == null || mod.Name == null)
            {
                gridModName.Visibility = Visibility.Collapsed;
                gridModInfo.Visibility = Visibility.Collapsed;
                PreviewModWebsite.Visibility = Visibility.Collapsed;
                PreviewModCategoryTagline.Visibility = Visibility.Collapsed;
                try
                {
                    BitmapImage bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri("pack://application:,,,/images/Gradient.png");
                    bitmap.EndInit();
                    PreviewModImage.Source = bitmap;
                }
                catch { }
                DoubleAnimation animation = new DoubleAnimation
                {
                    To = 0,
                    Duration = new TimeSpan(0),
                };
                ModOptions.BeginAnimation(RowDefinition.MaxHeightProperty, animation);
            }
            else
            {
                gridModName.Visibility = Visibility.Visible;
                gridModInfo.Visibility = Visibility.Visible;
                PreviewModCategoryTagline.Visibility = !String.IsNullOrEmpty(mod.Category) ? Visibility.Visible : Visibility.Collapsed;
                PreviewModName.Text = mod.DisplayName;
                PreviewModVersion.Text = mod.CurrentVersion?.ToString() ?? "";
                PreviewModRelease.Text = mod.ReleaseDate ?? "";
                PreviewModReleaseOriginal.Text = mod.ReleaseDateOriginal ?? PreviewModRelease.Text;
                if (PreviewModRelease.Text == "" && PreviewModReleaseOriginal.Text != "") PreviewModRelease.Text = PreviewModReleaseOriginal.Text;
                PreviewModAuthor.Text = mod.Author ?? "Unknown";
                PreviewModDescription.Text = String.IsNullOrEmpty(mod.Description) ? "No description." : mod.DisplayDescription;
                if (mod.IncompatibleWith != null && mod.IncompatibleWith != "" && !mod.Description.Contains("⚠️"))
                    mod.Description = $"⚠️ The mod is incompatible with: {mod.IncompatibleWith}.\n\n{mod.Description}";
                PreviewModReleaseNotes.Text = mod.PatchNotes ?? "";
                PreviewModCategory.Text = mod.Category ?? "Unknown";
                PreviewModWebsite.ToolTip = null;
                UiGrid.MakeTooltip(PreviewModWebsite, mod.Website ?? String.Empty, "", "hand");
                PreviewModWebsite.IsEnabled = !String.IsNullOrEmpty(mod.Website);
                PreviewModWebsite.Visibility = PreviewModWebsite.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
                ReleaseNotesBlock.Visibility = PreviewModReleaseNotes.Text == "" ? Visibility.Collapsed : Visibility.Visible;

                Mod installedVersion = Mod.SearchMod(ModListInstalled, mod);
                if (installedVersion != null)
                {
                    foreach (Mod subMod in mod.SubMod)
                    {
                        Mod installedSub = Mod.SearchWithPath(installedVersion.SubMod, subMod.InstallationPath);
                        if (installedSub != null)
                            subMod.IsActive = installedSub.IsActive;
                    }
                }

                Int32 nOptions = PopulateModOptions(mod, tabCtrlMain.SelectedIndex == 0);
                ModOptionsHeaderLabel.Content = $"{Lang.Res["ModEditor.SubModPanel"]} ({nOptions})";
                DoubleAnimation animation = new DoubleAnimation
                {
                    To = nOptions > 0 ? (String)ModOptionsHeaderArrow.Content == "▲" ? ModOptionsHeaderButton.ActualHeight : GroupModInfoWrapper.ActualHeight : 0,
                    Duration = new TimeSpan(0),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                };
                ModOptions.BeginAnimation(RowDefinition.MaxHeightProperty, animation);
                ModOptionsGrid.MaxHeight = GroupModInfoWrapper.ActualHeight;
                ModOptionsScrollViewer.ScrollToTop();
                ModOptionsScrollViewer.ScrollToLeftEnd();

                if (mod.PreviewImage == null)
                {
                    if (tabCtrlMain.SelectedIndex == 0 && mod.PreviewFile != null)
                    {
                        String imagePath = $"./{mod.InstallationPath}/{mod.PreviewFile}";
                        if (File.Exists(imagePath))
                        {
                            try
                            {
                                mod.PreviewImage = new BitmapImage();
                                mod.PreviewImage.BeginInit();
                                mod.PreviewImage.UriSource = new Uri(imagePath, UriKind.Relative);
                                mod.PreviewImage.CacheOption = BitmapCacheOption.OnLoad;
                                mod.PreviewImage.EndInit();
                            }
                            catch { }
                        }
                    }
                    else if (tabCtrlMain.SelectedIndex == 0 && mod.PreviewFileUrl != null)
                    {
                        try
                        {
                            mod.PreviewImage = new BitmapImage(new Uri(mod.PreviewFileUrl, UriKind.Absolute));
                            mod.PreviewImage.DownloadCompleted += OnPreviewFileDownloaded;
                        }
                        catch { }
                    }
                    else if (tabCtrlMain.SelectedIndex == 1 && mod.PreviewFileUrl != null)
                    {
                        try
                        {
                            mod.PreviewImage = new BitmapImage(new Uri(mod.PreviewFileUrl, UriKind.Absolute));
                            mod.PreviewImage.DownloadCompleted += OnPreviewFileDownloaded;
                        }
                        catch { }
                    }
                }
                if (mod.PreviewImage == null)
                {
                    try
                    {
                        BitmapImage bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.UriSource = new Uri("pack://application:,,,/images/Gradient.png");
                        bitmap.EndInit();
                        PreviewModImage.Source = bitmap;
                    }
                    catch { }
                }
                else if (mod.PreviewImage.IsDownloading)
                {
                    PreviewModImage.Source = mod.PreviewImage;
                }
                else
                {
                    PreviewModImage.Source = mod.PreviewImage;
                }
            }
        }

        private Int32 PopulateModOptions(Mod mod, Boolean isEnabled)
        {
            ModOptionsPanel.Children.Clear();
            Int32 count = 0;
            foreach (Mod submod in mod.SubMod)
            {
                if (submod.ActivateWithMod != null || submod.ActivateWithoutMod != null)
                    continue;
                if (submod.IsHeader)
                {
                    TextBlock textbloc = new TextBlock();
                    textbloc.Text = submod.Name;
                    textbloc.TextAlignment = TextAlignment.Center;
                    textbloc.HorizontalAlignment = HorizontalAlignment.Center;
                    textbloc.FontStretch = FontStretch.FromOpenTypeStretch(9);
                    textbloc.FontWeight = FontWeight.FromOpenTypeWeight(500);
                    textbloc.FontSize = 14;
                    textbloc.VerticalAlignment = VerticalAlignment.Center;
                    textbloc.Margin = new Thickness(0);
                    textbloc.Height = 18;
                    textbloc.Padding = new Thickness(0);
                    textbloc.SetValue(TextBlock.FontFamilyProperty, Application.Current.FindResource("CenturyGothic") as FontFamily);
                    Border border = new Border();
                    border.SetResourceReference(Border.BackgroundProperty, "BrushAccentColor");
                    border.CornerRadius = new CornerRadius(5);
                    border.Margin = new Thickness(0, 7, 0, 7);
                    border.Height = 20;
                    border.HorizontalAlignment = HorizontalAlignment.Stretch;
                    border.VerticalAlignment = VerticalAlignment.Center;
                    border.Child = textbloc;
                    ModOptionsPanel.Children.Add(border);
                    continue;
                }
                CheckBox checkBox = new CheckBox();
                checkBox.Tag = submod;
                checkBox.Content = submod.Name;
                checkBox.IsChecked = submod.IsActive && isEnabled;
                checkBox.IsEnabled = isEnabled && mod.IsActive;
                checkBox.Style = (Style)Application.Current.FindResource("CheckBoxStyle");
                checkBox.Margin = new Thickness(0, 0, 0, 4);
                GamepadNavigation.SetParticipation(checkBox, NavigationParticipation.Include);

                checkBox.Checked += SubMod_CheckChanged;
                checkBox.Unchecked += SubMod_CheckChanged;

                Grid grid = new Grid();
                grid.Children.Add(checkBox);
                GamepadNavigation.SetTooltipOwner(checkBox, grid);
                ModOptionsPanel.Children.Add(grid);

                if (!String.IsNullOrEmpty(submod.Description))
                {
                    String previewPath = "";
                    if (!String.IsNullOrEmpty(submod.PreviewFile))
                        previewPath = $"./{submod.ParentMod.InstallationPath}/{submod.PreviewFile}";
                    if (!String.IsNullOrEmpty(submod.PreviewFileUrl) && (String.IsNullOrEmpty(submod.PreviewFile) || !File.Exists(previewPath)))
                        previewPath = submod.PreviewFileUrl;
                    UiGrid.MakeTooltip(grid, submod.Description, previewPath, "", placement: System.Windows.Controls.Primitives.PlacementMode.Left);
                }
                count++;
            }

            return count;
        }

        private Boolean preventCheckLoop = false;
        private void SubMod_CheckChanged(Object sender, RoutedEventArgs e)
        {
            if (preventCheckLoop) return;

            CheckBox checkbox = sender as CheckBox;
            Mod mod = (Mod)checkbox.Tag;
            mod.IsActive = checkbox.IsChecked == true;

            if (mod.Group != null && checkbox.IsChecked == true)
            {
                // Deactivate all other sub-mods in the group
                foreach (Mod submod in mod.ParentMod.SubMod)
                {
                    if (submod == mod || submod.Group != mod.Group)
                        continue;
                    submod.IsActive = false;
                }
            }
            else if (mod.Group != null && checkbox.IsChecked == false)
            {
                // Activate the default of the group if found
                Mod defaultmod = null;
                foreach (Mod submod in mod.ParentMod.SubMod)
                {
                    if (submod.Group == mod.Group && submod.IsDefault)
                    {
                        defaultmod = submod;
                        break;
                    }
                }
                if (defaultmod != null) defaultmod.IsActive = true;
            }

            RefreshModOptions();
            UpdateLauncherTheme();
            // Save
            UpdateModSettings();
        }

        private void RefreshModOptions()
        {
            // Refresh the checkboxes
            preventCheckLoop = true;
            foreach (var el in ModOptionsPanel.Children)
            {
                if (el is not Grid grid) continue;
                CheckBox option = grid.Children[0] as CheckBox;
                option.IsEnabled = ((Mod)option.Tag).ParentMod.IsActive;
                option.IsChecked = ((Mod)option.Tag).IsActive;
            }
            preventCheckLoop = false;
        }

        private void UpdateCatalogInstallationState()
        {
            Boolean areThereNewMods = false;

            foreach (Mod mod in ModListCatalog)
            {
                if (Mod.SearchMod(DownloadList, mod) != null)
                    mod.Installed = WaitingEmoji;
                else if (Mod.SearchMod(ModListInstalled, mod) != null && Mod.SearchMod(ModListInstalled, mod).IsOutdated)
                    mod.Installed = UpdateEmoji;
                else if (Mod.SearchMod(ModListInstalled, mod) != null)
                    mod.Installed = InstalledEmoji;

                else
                    mod.Installed = "";

                if (mod.IsNewAndNotInstalled)
                    areThereNewMods = true;
            }

            AreThereNewMods = areThereNewMods;
            lstCatalogMods.Items.Refresh();
        }

        private void UpdateInstalledPriorityValue()
        {
            for (Int32 i = 0; i < ModListInstalled.Count; i++)
            {
                Mod mod = Mod.SearchMod(ModListCatalog, ModListInstalled[i]);
                if (mod != null)
                    ModListInstalled[i].Priority = mod.Priority;
            }
            lstMods.Items.Refresh();
            UpdateModSettings();
        }

        private void SortCatalog(MethodInfo sortGetter, Boolean ascending)
        {
            if (sortGetter == null || sortGetter.DeclaringType != typeof(Mod) || sortGetter.ReturnType.GetInterface(nameof(IComparable)) == null || sortGetter.GetParameters().Length > 0)
                return;
            List<Mod> catalogList = new List<Mod>(ModListCatalog);
            catalogList.Sort(delegate (Mod a, Mod b)
            {
                IComparable ac = sortGetter.Invoke(a, null) as IComparable;
                IComparable bc = sortGetter.Invoke(b, null) as IComparable;
                if (ac == null && bc == null)
                    return 0;
                if (ac == null)
                    return 1;
                if (bc == null)
                    return -1;
                return ascending ? ac.CompareTo(bc) : -ac.CompareTo(bc);
            });
            ModListCatalog = new ObservableCollection<Mod>(catalogList);
            InitializeCatalogListView();
        }

        public void LoadModSettings()
        {
            ModListInstalled.Clear();
            try
            {
                IniFile iniFile = IniFile.MemoriaIni;

                // FolderNames
                String str = iniFile.GetSetting("Mod", "FolderNames");
                str = str.Trim().Trim('"');
                String[] iniModActiveList = Regex.Split(str, @""",\s*""");
                // Priorities
                str = iniFile.GetSetting("Mod", "Priorities");
                str = str.Trim().Trim('"');
                String[] iniModPriorityList = Regex.Split(str, @""",\s*""");
                // ActiveSubMods
                str = iniFile.GetSetting("Mod", "ActiveSubMods");
                str = str.Trim().Trim('"');
                String[] activeSubModList = Regex.Split(str, @""",\s*""");

                String[][] listCouple = [iniModPriorityList, iniModActiveList];
                List<String> subModList = new List<String>();
                for (Int32 listI = 0; listI < 2; ++listI)
                {
                    for (Int32 i = 0; i < listCouple[listI].Length; ++i)
                    {
                        if (String.IsNullOrEmpty(listCouple[listI][i]))
                            continue;
                        if (!Directory.Exists(listCouple[listI][i]))
                            continue;
                        if (listCouple[listI][i].Contains('/'))
                        {
                            if (listI == 1)
                                subModList.Add(listCouple[listI][i]);
                            continue;
                        }
                        Mod mod = Mod.SearchWithPath(ModListInstalled, listCouple[listI][i]);
                        if (mod != null)
                        {
                            if (listI == 1)
                                mod.IsActive = true;
                            continue;
                        }
                        GenerateAutomaticDescriptionFile(listCouple[listI][i]);
                        if (File.Exists(listCouple[listI][i] + "/" + Mod.DESCRIPTION_FILE))
                            mod = new Mod(listCouple[listI][i]);
                        else
                            mod = new Mod(listCouple[listI][i], listCouple[listI][i]);
                        if (listI == 1)
                            mod.IsActive = true;
                        ModListInstalled.Add(mod);
                    }
                }

                foreach (Mod mod in ModListInstalled)
                    foreach (Mod sub in mod.SubMod)
                        if (activeSubModList.Contains($"{mod.InstallationPath}/{sub.InstallationPath}"))
                            sub.IsActive = true;

                foreach (String path in subModList)
                {
                    Int32 sepIndex = path.IndexOf("/");
                    String mainModPath = path.Substring(0, sepIndex);
                    String subModPath = path.Substring(sepIndex + 1);
                    Mod mod = Mod.SearchWithPath(ModListInstalled, mainModPath);
                    if (mod.SubMod == null)
                        continue;
                    foreach (Mod sub in mod.SubMod)
                        if (sub.InstallationPath == subModPath)
                            sub.IsActive = true;
                }
            }
            catch (Exception ex) { UiHelper.ShowError(Application.Current.MainWindow, ex); }
        }

        public void UpdateModSettings()
        {
            try
            {
                List<String> iniModActiveList = new List<String>();
                List<String> iniModActiveSubList = new List<String>();
                List<String> iniModPriorityList = new List<String>();

                foreach (Mod mod in ModListInstalled)
                {
                    // Saving the priority
                    iniModPriorityList.Add(mod.InstallationPath);

                    AutoActivateSubMods(mod);
                    foreach (Mod submod in mod.SubMod)
                    {
                        // Making sure the default of the group is active if none selected
                        if (submod.Group == null) continue;
                        Mod defaultmod = null;
                        foreach (Mod groupMod in mod.SubMod)
                        {
                            if (groupMod.Group != submod.Group) continue;
                            if (groupMod.IsDefault) defaultmod = groupMod;
                            if (groupMod.IsActive)
                            {
                                // We found an active mod in the group
                                defaultmod = null;
                                break;
                            }
                        }
                        if (defaultmod != null) defaultmod.IsActive = true;
                    }
                    // Saving the active sub-mods
                    foreach (Mod submod in mod.SubMod)
                        if (submod.IsActive && submod.ActivateWithMod == null && submod.ActivateWithoutMod == null)
                            iniModActiveSubList.Add($"{mod.InstallationPath}/{submod.InstallationPath}");

                    // Save active mods
                    if (!mod.IsActive) continue;
                    foreach (String path in mod.EnumerateModAndSubModFoldersOrdered(true))
                    {
                        // Only add existing paths
                        if (Directory.Exists(path))
                            iniModActiveList.Add(path);
                    }
                }

                IniFile iniFile = IniFile.MemoriaIni;
                iniFile.SetSetting("Mod", "FolderNames", iniModActiveList.Count > 0 ? "\"" + String.Join("\", \"", iniModActiveList) + "\"" : "");
                iniFile.SetSetting("Mod", "Priorities", iniModPriorityList.Count > 0 ? "\"" + String.Join("\", \"", iniModPriorityList) + "\"" : "");
                iniFile.SetSetting("Mod", "ActiveSubMods", iniModActiveSubList.Count > 0 ? "\"" + String.Join("\", \"", iniModActiveSubList) + "\"" : "");
                iniFile.Save();
            }
            catch (Exception ex) { UiHelper.ShowError(Application.Current.MainWindow, ex); }
        }

        private void SetupFrameLang()
        {
            GroupModInfo.SetResourceReference(TabItem.HeaderProperty, "ModEditor.ModInfos");
            PreviewModWebsite.SetResourceReference(ContentProperty, "ModEditor.Website");
            CaptionModAuthor.SetResourceReference(TextBlock.TextProperty, "ModEditor.Author");
            CaptionModRelease.SetResourceReference(TextBlock.TextProperty, "ModEditor.Release");
            CaptionModReleaseOriginal.SetResourceReference(TextBlock.TextProperty, "ModEditor.ReleaseOriginal");
            CaptionModReleaseNotes.SetResourceReference(TextBlock.TextProperty, "ModEditor.ReleaseNotes");
            tabMyMods.SetResourceReference(TextBlock.TextProperty, "ModEditor.TabMyMods");

            GridViewColumnHeader header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Name");
            colMyModsName.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Category");
            colMyModsCategory.Header = header;

            tabCatalog.SetResourceReference(TextBlock.TextProperty, "ModEditor.TabCatalog");

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Mod");
            colDownloadName.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Progress");
            colDownloadProgress.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Speed");
            colDownloadSpeed.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.TimeLeft");
            colDownloadTimeLeft.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Name");
            header.Click += OnClickCatalogHeader;
            colCatalogName.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Author");
            header.Click += OnClickCatalogHeader;
            colCatalogAuthor.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Category");
            header.Click += OnClickCatalogHeader;
            colCatalogCategory.Header = header;

            header = new GridViewColumnHeader();
            header.SetResourceReference(ContentProperty, "ModEditor.Release");
            header.Click += OnClickCatalogHeader;
            colCatalogReleaseDate.Header = header;

            header = new GridViewColumnHeader() { Content = "" };
            header.Click += OnClickCatalogHeader;
            colCatalogInstalled.Header = header;

            header = new GridViewColumnHeader() { Content = ActiveEmoji };
            header.Click += OnClickActiveHeader;
            colMyModsActive.Header = header;
        }

        private Mod currentMod;
        private Mod downloadingMod;
        private readonly ModInstallationFileSystem _modFileSystem;
        private readonly ModDescriptionFile _modDescriptionFile;
        private readonly ModArchiveInspector _modArchiveInspector = new();
        private readonly SingleFileModInstaller _singleFileModInstaller;
        private DateTime downloadBytesTime;
        private readonly ArchiveExtractor _archiveExtractor;
        private DownloadFileOperation downloadClient;
        private DownloadFileOperation downloadCatalogClient;
        private object ascendingSortedColumn = null;

        private const String CATALOG_PATH = "./ModCatalog.xml";
    }
}
