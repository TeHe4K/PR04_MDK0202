using System.Collections.ObjectModel;
using System.Drawing;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Cursors = System.Windows.Input.Cursors;
using Pen = System.Windows.Media.Pen;
using Microsoft.Win32;

namespace Client_WPF
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private ObservableCollection<FileEntry> entries = new();
        public static readonly FtpClient client = new();
        public MainWindow()
        {
            InitializeComponent();
            listFiles.ItemsSource = entries;
            this.listFiles.MouseDoubleClick += listFiles_DoubleClick;
        }

        private const string TagUp = "up";
        private const string TagFolder = "folder";
        private const string TagFile = "file";

        // Путь относительно корневой папки пользователя, например ["Docs", "2026"]
        private readonly List<string> path = new List<string>();

        private void Main_Load(object sender, EventArgs e)
        {
            UpdateButtons();
        }

        public static ImageSource FromIcon(Icon icon)
        {
            return Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        }

        class FileEntry
        {
            public string Name { get; set; }
            public bool IsFolder { get; set; }
            public object Tag { get; set; }

            public static ImageSource FolderIcon { get; } = CreateIcon(Brushes.Goldenrod);
            public static ImageSource FileIcon { get; } = CreateIcon(Brushes.DimGray);

            private static ImageSource CreateIcon(Brush brush)
            {
                var drawing = new DrawingGroup();
                using (var dc = drawing.Open())
                {
                    dc.DrawRectangle(brush, new Pen(Brushes.Gray, 1),
                        new Rect(2, 2, 12, 10));   // тельце
                }
                var image = new DrawingImage(drawing);
                image.Freeze();   // обязательно для производительности
                return image;
            }

            public ImageSource Icon => IsFolder ? FolderIcon : FileIcon;
        }




        // ---------- Подключение ----------

        private async void btnConnect_Click(object sender, EventArgs e)
        {
            IPAddress ip;
            int port;
            if (!IPAddress.TryParse(txtIp.Text.Trim(), out ip))
            {
                ShowError("Неверный IP-адрес");
                return;
            }
            if (!int.TryParse(txtPort.Text.Trim(), out port) || port < 1 || port > 65535)
            {
                ShowError("Неверный порт");
                return;
            }
            string login = txtLogin.Text.Trim();
            string password = txtPassword.Text;
            if (login == "" || password == "" || login.Contains(" ") || password.Contains(" "))
            {
                ShowError("Введите логин и пароль (без пробелов)");
                return;
            }

            client.Ip = ip;
            client.Port = port;
            SetBusy(true, "Подключение...");
            try
            {
                await Task.Run(() => client.Connect(login, password));
                List<string> items = await Task.Run(() => client.Cd(null));
                path.Clear();
                ShowItems(items);
                SetStatus("Подключено как " + login);
            }
            catch (Exception ex)
            {
                ShowError("Не удалось подключиться: " + ex.Message);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        // ---------- Навигация ----------

        private async Task Navigate(string folder)
        {
            SetBusy(true, "Загрузка списка...");
            try
            {
                List<string> items = await Task.Run(() => client.Cd(folder));
                if (folder == "..")
                {
                    if (path.Count > 0)
                        path.RemoveAt(path.Count - 1);
                }
                else if (folder != ".")
                {
                    path.Add(folder);
                }
                ShowItems(items);
                SetStatus("Готово");
            }
            catch (Exception ex)
            {
                ShowError(ex.Message);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void ShowItems(List<string> items)
        {
            entries.Clear();
            if (path.Count > 0)
                entries.Add(new FileEntry { Name = "..", IsFolder = true, Tag = TagUp });

            foreach (string name in items)
            {
                bool isFolder = name.EndsWith("/");
                entries.Add(new FileEntry
                {
                    Name = isFolder ? name.TrimEnd('/') : name,
                    IsFolder = isFolder,
                    Tag = isFolder ? TagFolder : TagFile
                });
            }
        }

        private async void listFiles_DoubleClick(object sender, EventArgs e)
        {
            if (listFiles.SelectedItems.Count == 0)
                return;
            FileEntry item = (FileEntry)listFiles.SelectedItem;
            string tag = (string)item.Tag;
            if (tag == TagUp)
                await Navigate("..");
            else if (tag == TagFolder)
                await Navigate(item.Name);
            else
                await DownloadFile(item.Name);
        }

        private async void btnUp_Click(object sender, EventArgs e)
        {
            await Navigate("..");
        }

        private async void btnRefresh_Click(object sender, EventArgs e)
        {
            await Navigate(".");
        }

        // ---------- Скачивание и загрузка ----------

        private async void btnDownload_Click(object sender, EventArgs e)
        {
            if (listFiles.SelectedItems.Count == 0 || (string)listFiles.SelectedItem != TagFile)
            {
                ShowError("Выберите файл для скачивания");
                return;
            }
            await DownloadFile((string)listFiles.SelectedItem);
        }

        private async Task DownloadFile(string fileName)
        {
            string savePath;
            SaveFileDialog dialog = new()
            {
                FileName = fileName,
                Filter = "Все файлы (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true)
                return;
            savePath = dialog.FileName;


            SetBusy(true, "Скачивание " + fileName + "...");
            try
            {
                byte[] data = await Task.Run(() => client.Get(fileName));
                File.WriteAllBytes(savePath, data);
                SetStatus("Файл сохранён: " + savePath);
            }
            catch (Exception ex)
            {
                ShowError("Ошибка скачивания: " + ex.Message);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private async void btnUpload_Click(object sender, EventArgs e)
        {
            string localPath;
            OpenFileDialog dialog = new()
            {
                Filter = "Все файлы (*.*)|*.*"
            };

            if (dialog.ShowDialog(this) != true)
                return;
            localPath = dialog.FileName;


            SetBusy(true, "Загрузка " + Path.GetFileName(localPath) + "...");
            string result;
            try
            {
                result = await Task.Run(() => client.Upload(localPath));
            }
            catch (Exception ex)
            {
                ShowError("Ошибка загрузки: " + ex.Message);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }
            await Navigate(".");
            SetStatus(result);
        }

        // ---------- Вспомогательное ----------

        private void SetBusy(bool busy, string status)
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {

            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            listFiles.IsEnabled = !busy;
            if (status != null)
                SetStatus(status);
            if (!busy)
                UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool connected = client.IsConnected;
            btnUp.IsEnabled = connected && path.Count > 0;
            btnRefresh.IsEnabled = connected;
            btnDownload.IsEnabled = connected;
            btnUpload.IsEnabled = connected;
        }

        private void SetStatus(string text)
        {
            lblStatus.Content = text;
        }

        private void ShowError(string text)
        {
            SetStatus(text);
            System.Windows.MessageBox.Show("Ошибка");
        }
    }
}