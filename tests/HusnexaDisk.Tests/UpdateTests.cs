using System.Net;
using System.Security.Cryptography;
using HusnexaDisk.Core.Update;

namespace HusnexaDisk.Tests;

public class UpdateTests
{
    private static readonly byte[] Content = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7))];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();
    private static readonly Version Now = new(1, 13, 0, 0);

    private static string Answer(string tag = "v1.14.0", string more = "", string? hash = null, string name = "1.14.0") => $$"""
        {"tag_name":"{{tag}}","draft":false,"prerelease":false{{more}},"assets":[
        {"name":"SHA256SUMS.txt","digest":"sha256:00","size":5},
        {"name":"HusnexaDisk-Portable-{{name}}.exe","digest":"sha256:{{hash ?? Hash}}","size":200000},
        {"name":"HusnexaDisk-Setup-{{name}}.exe","digest":"sha256:{{hash ?? Hash}}","size":200000,"browser_download_url":"https://example.com/other.exe"}]}
        """;

    private sealed class Fake(string answer, byte[] file) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
        {
            Asked.Add(r.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = Asked[^1] == Updater.Latest ? new StringContent(answer) : new ByteArrayContent(file) });
        }
    }

    [Theory, InlineData("v1.14.0", true), InlineData("v1.13.1", true), InlineData("v2.0.0", true), InlineData("v1.13.0", false), InlineData("v1.12.9", false), InlineData("v1.9.0", false),
        InlineData("latest", false), InlineData("v1.14.0/../x", false)]
    public void Only_a_newer_version_counts(string tag, bool newer) =>
        Assert.Equal(newer, Updater.Read(Answer(tag, name: tag.TrimStart('v')), Now, true) is not null);

    [Fact]
    public void The_file_fits_the_way_the_app_got_here_and_comes_only_from_the_project()
    {
        Assert.Equal(Updater.Home + "/releases/download/v1.14.0/HusnexaDisk-Setup-1.14.0.exe", Updater.Read(Answer(), Now, true)!.Address);
        Assert.Equal(Updater.Home + "/releases/download/v1.14.0/HusnexaDisk-Portable-1.14.0.exe", Updater.Read(Answer(), Now, false)!.Address);
    }

    [Theory, InlineData("not json"), InlineData("{}"), InlineData("[]"), InlineData("""{"tag_name":5,"draft":false,"prerelease":false}""")]
    public void A_strange_answer_is_no_update(string answer) => Assert.Null(Updater.Read(answer, Now, true));

    [Fact]
    public void Drafts_and_files_without_a_checksum_are_no_update()
    {
        Assert.Null(Updater.Read(Answer().Replace("\"draft\":false", "\"draft\":true"), Now, true));
        Assert.Null(Updater.Read(Answer().Replace("\"prerelease\":false", "\"prerelease\":true"), Now, true));
        Assert.Null(Updater.Read(Answer(hash: "12"), Now, true));
        Assert.Null(Updater.Read(Answer(name: "1.13.9"), Now, true));
    }

    [Fact]
    public async Task A_fetched_file_is_checked_and_cannot_be_changed_while_it_is_open()
    {
        using var t = new TempFolder();
        var u = new Updater(t.Path, Now, new Fake(Answer(), Content));
        var found = await u.LookAsync(true);
        using (var file = await u.FetchAsync(found!))
        {
            Assert.Equal(Content.Length, file.Length);
            Assert.ThrowsAny<IOException>(() => File.WriteAllText(file.Name, "other"));
            Assert.ThrowsAny<IOException>(() => File.Delete(file.Name));
        }
        u.Forget();
        Assert.False(Directory.Exists(Path.Combine(t.Path, "update")));
    }

    [Theory, InlineData(0), InlineData(1), InlineData(-1)]
    public async Task A_wrong_file_is_removed(int change)
    {
        using var t = new TempFolder();
        byte[] other = change == 0 ? [.. Content] : change > 0 ? [.. Content, 1] : Content[..^1];
        if (change == 0) other[100] ^= 1;
        var u = new Updater(t.Path, Now, new Fake(Answer(), other));
        var found = await u.LookAsync(true);
        await Assert.ThrowsAsync<InvalidDataException>(() => u.FetchAsync(found!));
        Assert.False(Directory.Exists(Path.Combine(t.Path, "update")));
    }

    [Fact]
    public async Task It_finds_the_same_version_again_at_the_next_start()
    {
        using var t = new TempFolder();
        // Written by 1.13, which looked once a day.
        File.WriteAllText(Path.Combine(t.Path, "update.json"), """{"Automatic":false,"LastLook":"2026-12-24T04:22:27Z","LastRun":"1.13.1"}""");
        var u = new Updater(t.Path, Now, new Fake(Answer(), Content));
        Assert.Equal(new UpdateSettings(false, "1.13.1"), u.Settings);
        u.Settings = u.Settings with { Automatic = true };
        Assert.NotNull(await u.LookAsync(true));
        var next = new Updater(t.Path, Now, new Fake(Answer(), Content));
        Assert.True(next.Settings.Automatic);
        Assert.NotNull(await next.LookAsync(true));
    }

    [Fact]
    public async Task The_portable_exe_is_replaced_or_stays_as_it_was()
    {
        using var t = new TempFolder();
        string exe = Path.Combine(t.Path, "app.exe"), source = Path.Combine(t.Path, "source");
        File.WriteAllText(exe, "old");
        File.WriteAllText(source, "new");
        using var file = File.OpenRead(source);
        Updater.Replace(exe, file);
        Assert.Equal("new", File.ReadAllText(exe));
        await Updater.RemoveOldAsync(exe);
        Assert.Equal(["app.exe", "source"], Directory.GetFiles(t.Path).Select(Path.GetFileName).Order());

        File.WriteAllText(exe, "old");
        using (new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.None)) // cannot be renamed
            Assert.ThrowsAny<IOException>(() => Updater.Replace(exe, file));
        Assert.Equal("old", File.ReadAllText(exe));
        Assert.Equal(["app.exe", "source"], Directory.GetFiles(t.Path).Select(Path.GetFileName).Order());
    }
}
