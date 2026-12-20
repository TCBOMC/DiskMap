using System;
using System.Threading.Tasks;
using DiskMap.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace DiskMap.Services;

/// <summary>发现新版本时的更新确认弹窗。</summary>
public static class UpdateDialog
{
    public static async Task ShowAsync(XamlRoot xamlRoot, ElementTheme theme, UpdateInfo info)
    {
        LocalizationService loc = LocalizationService.Instance;

        var message = new TextBlock
        {
            Text = L10n.Fmt("发现新版本说明", UpdateService.CurrentVersionText, info.Version),
            TextWrapping = TextWrapping.Wrap,
        };

        var copyButton = new Button
        {
            Content = loc.Get("复制下载链接"),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        var statusText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var progressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Visibility = Visibility.Collapsed,
        };

        var disableCheck = new CheckBox
        {
            Content = loc.Get("关闭检查更新功能"),
            IsChecked = !AppSettings.Load().CheckForUpdates,
        };

        copyButton.Click += (_, _) =>
        {
            try
            {
                var package = new DataPackage();
                package.SetText(info.DownloadUrl);
                Clipboard.SetContent(package);
                Clipboard.Flush();
                copyButton.Content = loc.Get("已复制下载链接");
            }
            catch
            {
                // 剪贴板被占用等异常时忽略
            }
        };

        disableCheck.Checked += (_, _) =>
        {
            var settings = AppSettings.Load();
            settings.CheckForUpdates = false;
            settings.Save();
        };
        disableCheck.Unchecked += (_, _) =>
        {
            var settings = AppSettings.Load();
            settings.CheckForUpdates = true;
            settings.Save();
        };

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(message);
        panel.Children.Add(copyButton);
        panel.Children.Add(disableCheck);
        panel.Children.Add(statusText);
        panel.Children.Add(progressBar);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            RequestedTheme = theme,
            Title = loc.Get("发现新版本"),
            Content = panel,
            // 左：取消（Primary 槽位，非默认样式）；右：更新（Close 槽位 + 默认按钮高亮）
            PrimaryButtonText = loc.Get("取消"),
            CloseButtonText = loc.Get("更新"),
            DefaultButton = ContentDialogButton.Close,
        };

        bool downloading = false;
        bool allowClose = false;

        dialog.Closing += (_, args) =>
        {
            // 下载过程中禁止关闭弹窗
            if (downloading && !allowClose) args.Cancel = true;
        };

        dialog.CloseButtonClick += async (sender, args) =>
        {
            if (downloading)
            {
                args.Cancel = true;
                return;
            }

            ContentDialogButtonClickDeferral deferral = args.GetDeferral();
            downloading = true;
            sender.IsPrimaryButtonEnabled = false;

            statusText.Text = loc.Get("正在下载更新…");
            statusText.Visibility = Visibility.Visible;
            progressBar.Value = 0;
            progressBar.IsIndeterminate = true;
            progressBar.Visibility = Visibility.Visible;

            try
            {
                var progress = new Progress<double>(ratio =>
                {
                    progressBar.IsIndeterminate = false;
                    progressBar.Value = Math.Clamp(ratio, 0d, 1d) * 100d;
                });

                string installerPath = await UpdateService.DownloadInstallerAsync(info, progress);

                allowClose = true;
                downloading = false;
                deferral.Complete();

                // 弹窗关闭后启动安装包，并退出当前程序，便于安装程序覆盖正在运行的文件
                var dispatcher = xamlRoot.Content?.DispatcherQueue;
                void LaunchAndExit()
                {
                    UpdateService.LaunchInstaller(installerPath);
                    Application.Current.Exit();
                }
                if (dispatcher != null) dispatcher.TryEnqueue(LaunchAndExit);
                else LaunchAndExit();
            }
            catch (Exception)
            {
                downloading = false;
                args.Cancel = true;
                progressBar.Visibility = Visibility.Collapsed;
                statusText.Text = loc.Get("下载更新失败");
                sender.IsPrimaryButtonEnabled = true;
                deferral.Complete();
            }
        };

        try
        {
            await dialog.ShowAsync();
        }
        catch
        {
            // 已有其它弹窗打开等情况下忽略
        }
    }
}
