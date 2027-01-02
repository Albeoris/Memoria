using Memoria.Launcher.Tests.Infrastructure;
using Memoria.Prime;
using System.Threading.Channels;
using Xunit;

namespace Memoria.Launcher.Tests.IO;

public sealed class MemoriaFileSystemWatcherTests
{
    [Theory]
    [InlineData("AudioEffects.csv", "AudioEffects.CSV", "OtherAudioEffects.csv")]
    [InlineData("*BattleVoiceEffects.txt", "MyBattleVoiceEffects.txt", "BattleVoiceEffects.txt.bak")]
    public async Task Recursive_watcher_matches_the_file_name_and_reports_the_relative_path(String filter, String fileName, String ignoredName)
    {
        using TemporaryDirectory root = new();
        String directory = Directory.CreateDirectory(Path.Combine(root.FullPath, "Мод", "Voices")).FullName;
        String path = Path.Combine(directory, fileName);
        String ignoredPath = Path.Combine(directory, ignoredName);
        File.WriteAllText(path, "initial");
        File.WriteAllText(ignoredPath, "initial");
        using MemoriaFileSystemWatcher watcher = new(root.FullPath, filter)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite
        };
        ChannelReader<FileSystemEventArgs> events = StartWatching(watcher);

        File.AppendAllText(ignoredPath, "ignored");
        File.AppendAllText(path, "changed");

        FileSystemEventArgs change = await NextEvent(events);
        Assert.Equal(WatcherChangeTypes.Changed, change.ChangeType);
        Assert.Equal(Path.GetRelativePath(root.FullPath, path), change.Name);
        Assert.Equal(path, change.FullPath);
    }

    [Fact]
    public async Task Nonrecursive_watcher_reports_creation_and_deletion_in_its_directory_only()
    {
        using TemporaryDirectory root = new();
        String child = Directory.CreateDirectory(Path.Combine(root.FullPath, "child")).FullName;
        using MemoriaFileSystemWatcher watcher = new(root.FullPath, "*.*") { NotifyFilter = NotifyFilters.FileName };
        ChannelReader<FileSystemEventArgs> events = StartWatching(watcher);
        watcher.EnableRaisingEvents = false;
        File.WriteAllText(Path.Combine(root.FullPath, "disabled.txt"), "");
        watcher.EnableRaisingEvents = true;

        File.WriteAllText(Path.Combine(child, "nested.txt"), "");
        String path = Path.Combine(root.FullPath, "extensionless");
        File.WriteAllText(path, "");
        FileSystemEventArgs created = await NextEvent(events);
        Assert.Equal(WatcherChangeTypes.Created, created.ChangeType);
        Assert.Equal(path, created.FullPath);

        File.Delete(path);
        FileSystemEventArgs deleted = await NextEvent(events);
        Assert.Equal(WatcherChangeTypes.Deleted, deleted.ChangeType);
        Assert.Equal(path, deleted.FullPath);
    }

    [Fact]
    public void Missing_directory_reports_an_error_and_allows_retry()
    {
        using TemporaryDirectory root = new();
        String path = Directory.CreateDirectory(Path.Combine(root.FullPath, "Shaders")).FullName;
        using MemoriaFileSystemWatcher watcher = new(path);
        Exception? error = null;
        watcher.Error += (_, args) =>
        {
            error = args.GetException();
        };

        Directory.Delete(path);
        watcher.EnableRaisingEvents = true;
        Assert.NotNull(error);
        Assert.False(watcher.EnableRaisingEvents);

        Directory.CreateDirectory(path);
        watcher.EnableRaisingEvents = true;
        Assert.True(watcher.EnableRaisingEvents);
    }

    [Fact]
    public async Task Rename_matches_either_the_old_or_new_name()
    {
        using TemporaryDirectory root = new();
        String path = Path.Combine(root.FullPath, "trace.json");
        String temporary = path + ".tmp";
        File.WriteAllText(temporary, "{}");
        using MemoriaFileSystemWatcher watcher = new(root.FullPath)
        {
            Filter = "trace.json",
            NotifyFilter = NotifyFilters.FileName
        };
        ChannelReader<FileSystemEventArgs> events = StartWatching(watcher);

        File.Move(temporary, path);
        RenamedEventArgs renamedIn = Assert.IsType<RenamedEventArgs>(await NextEvent(events));
        Assert.Equal(temporary, renamedIn.OldFullPath);
        Assert.Equal(path, renamedIn.FullPath);

        File.Move(path, temporary);
        RenamedEventArgs renamedOut = Assert.IsType<RenamedEventArgs>(await NextEvent(events));
        Assert.Equal(path, renamedOut.OldFullPath);
        Assert.Equal(temporary, renamedOut.FullPath);
    }

    private static ChannelReader<FileSystemEventArgs> StartWatching(MemoriaFileSystemWatcher watcher)
    {
        Channel<FileSystemEventArgs> events = Channel.CreateUnbounded<FileSystemEventArgs>();
        void Record(Object? sender, FileSystemEventArgs args)
        {
            events.Writer.TryWrite(args);
        }

        watcher.Created += Record;
        watcher.Changed += Record;
        watcher.Deleted += Record;
        watcher.Renamed += Record;
        watcher.Error += (_, error) => events.Writer.TryComplete(error.GetException());
        watcher.EnableRaisingEvents = true;
        return events.Reader;
    }

    private static Task<FileSystemEventArgs> NextEvent(ChannelReader<FileSystemEventArgs> events)
    {
        return events.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
    }
}
