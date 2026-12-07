using System.Security.Cryptography;
using Xunit;

namespace Offload.Tests;

public sealed class OffloadTests : IDisposable
{
    private static readonly DateTime Saturday = new(2026, 6, 13, 15, 4, 5);
    private static readonly DateTime Sunday = new(2026, 6, 14, 11, 0, 0);

    private const string R6 = "Canon EOS R6";
    private const string FiveD = "Canon EOS 5D Mark IV";

    private readonly Sandbox _box = new();

    public void Dispose() => _box.Dispose();

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    [Fact]
    public void Copies_each_file_into_the_folder_of_its_shooting_day()
    {
        var first = _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        var second = _box.OnCard("DCIM/100CANON/IMG_0002.CR3", Sunday);
        var clip = _box.OnCard("DCIM/100CANON/MVI_0003.MP4", Sunday, size: 3_000_000);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("SAFE TO FORMAT. All 3 files are in the archive", output);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.DoesNotContain("different name", output);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001.CR3", "2026-06-14/IMG_0002.CR3", "2026-06-14/MVI_0003.MP4" },
            _box.ArchiveListing());
        Assert.Equal(first, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(second, File.ReadAllBytes(_box.InArchive("2026-06-14", "IMG_0002.CR3")));
        Assert.Equal(clip, File.ReadAllBytes(_box.InArchive("2026-06-14", "MVI_0003.MP4")));
        Assert.Equal(Saturday, File.GetLastWriteTime(_box.InArchive("2026-06-13", "IMG_0001.CR3")));

        Assert.Equal(first, File.ReadAllBytes(Path.Combine(_box.Card, "DCIM/100CANON/IMG_0001.CR3")));
    }

    [Fact]
    public void The_camera_the_pictures_name_is_given_with_what_was_found()
    {
        _box.OnCard("DCIM/100EOS5D/IMG_0001.CR2", Saturday, Sandbox.RawTakenAt(Saturday, FiveD));
        _box.OnCard("DCIM/100EOS5D/IMG_0001.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, FiveD));
        _box.OnCard("DCIM/100EOS5D/IMG_0002.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(5), FiveD));
        _box.OnCard("DCIM/100EOS5D/MVI_0003.MP4", Saturday);

        var (_, output) = _box.Offload();

        Assert.Contains(
            "Found 4 files to archive (5 KB) from 1 shooting day, taken with Canon EOS 5D Mark IV." + Environment.NewLine, output);
    }

    [Fact]
    public void A_card_with_only_clips_names_the_camera_that_the_file_beside_each_clip_gives()
    {
        static byte[] BesideClip(string device) => System.Text.Encoding.UTF8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<NonRealTimeMeta xmlns=\"urn:schemas-professionalDisc:nonRealTimeMeta:ver.2.00\" lastUpdate=\"2026-09-05T14:23:11+02:00\">\n" +
            "\t<Duration value=\"250\"/>\n" +
            $"\t{device}\n" +
            "</NonRealTimeMeta>\n");

        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001.MP4", Saturday);
        _box.OnCard(
            "PRIVATE/M4ROOT/CLIP/C0001M01.XML", Saturday,
            BesideClip("<Device manufacturer=\"Sony\" modelName=\"ILCE-7M4\" serialNo=\"04817733\"/>"));
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0002.MP4", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0002M01.XML", Saturday, BesideClip("<Device manufacturer=\"Sony\""));
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0003.MP4", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0003M01.XML", Saturday, BesideClip("<Device manufacturer=\"Sony\"/>"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("from 1 shooting day, taken with ILCE-7M4." + Environment.NewLine, output);
        Assert.Contains("SAFE TO FORMAT. All 6 files are in the archive", output);
    }

    [Fact]
    public void Clips_and_pictures_of_one_camera_name_it_once()
    {
        _box.OnCard("DCIM/100MSDCF/DSC00101.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, "ILCE-7M4"));
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001.MP4", Saturday);
        _box.OnCard(
            "PRIVATE/M4ROOT/CLIP/C0001M01.XML", Saturday,
            System.Text.Encoding.UTF8.GetBytes("<NonRealTimeMeta><Device manufacturer=\"Sony\" modelName=\"ILCE-7M4\"/></NonRealTimeMeta>"));

        var (_, output) = _box.Offload();

        Assert.Contains("from 1 shooting day, taken with ILCE-7M4." + Environment.NewLine, output);
    }

    [Fact]
    public void A_card_with_pictures_from_several_cameras_names_each_starting_with_the_one_that_took_most()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, R6));
        _box.OnCard("DCIM/IMG_0002.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(1), FiveD));
        _box.OnCard("DCIM/IMG_0003.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(2), FiveD));
        _box.OnCard("DCIM/IMG_0004.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(3), "ILCE-7M4"));
        _box.OnCard("DCIM/IMG_0005.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(4)));

        var (_, output) = _box.Offload();

        Assert.Contains("from 1 shooting day, taken with Canon EOS 5D Mark IV, Canon EOS R6 and ILCE-7M4." + Environment.NewLine, output);
    }

    [Fact]
    public void The_time_recorded_in_a_picture_decides_the_day_for_the_whole_shot()
    {
        var afterTheWedding = new DateTime(2026, 7, 1, 9, 0, 0);
        _box.OnCard("DCIM/IMG_0001.JPG", afterTheWedding, Sandbox.JpegTakenAt(Saturday));
        _box.OnCard("DCIM/IMG_0001.CR3", afterTheWedding);

        var (exitCode, _) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void Day_starts_option_keeps_shots_after_midnight_with_the_evening_before()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 14, 0, 30, 0)));
        _box.OnCard("DCIM/MVI_0002.MP4", new DateTime(2026, 6, 14, 3, 59, 0));
        _box.OnCard("DCIM/MVI_0003.MP4", new DateTime(2026, 6, 14, 4, 0, 0));

        var (exitCode, _) = _box.Offload("--day-starts", "04:00");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001.JPG", "2026-06-13/MVI_0002.MP4", "2026-06-14/MVI_0003.MP4" },
            _box.ArchiveListing());
    }

    [Fact]
    public void The_archive_remembers_its_start_of_day_so_a_later_run_needs_no_option()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 13, 23, 0, 0)));
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 14, 0, 30, 0)));

        var (exitCode, output) = _box.Offload("--day-starts", "04:00");
        var (laterExitCode, laterOutput) = _box.Offload();
        var (sameAgainExitCode, _) = _box.Offload("--day-starts", "4:00");

        Assert.Equal(0, exitCode);
        Assert.Contains("Shooting days in this archive start at 04:00 from now on; there is no need to give --day-starts again.", output);
        Assert.Equal(0, laterExitCode);
        Assert.Contains($"Archive  {_box.Archive} (shooting days start at 04:00)", laterOutput);
        Assert.Contains("2 already in the archive", laterOutput);
        Assert.DoesNotContain("from now on", laterOutput);
        Assert.Equal(0, sameAgainExitCode);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.JPG", "2026-06-13/IMG_0002.JPG" }, _box.ArchiveListing());
        Assert.Contains("day-starts 04:00", File.ReadAllLines(_box.InArchive("offload-settings.txt")));
    }

    [Theory]
    [InlineData(new[] { "--day-starts", "04:00" }, new[] { "--day-starts", "00:00" }, "start at 04:00, not 00:00.")]
    [InlineData(new string[0], new[] { "--day-starts", "04:00" }, "start at 00:00, not 04:00.")]
    public void A_different_start_of_day_from_the_archives_own_is_refused(string[] firstRun, string[] secondRun, string expected)
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 14, 0, 30, 0)));
        _box.Offload(firstRun);
        var archiveBefore = _box.ArchiveListing();

        var (exitCode, output) = _box.Offload(secondRun);

        Assert.Equal(2, exitCode);
        Assert.StartsWith("Stopped before copying anything. Shooting days in this archive " + expected, output);
        Assert.Contains(_box.InArchive("offload-settings.txt"), output);
        Assert.Equal(archiveBefore, _box.ArchiveListing());
    }

    [Fact]
    public void An_archive_from_before_the_start_of_day_was_kept_asks_for_it_once()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 14, 0, 30, 0)));
        _box.Offload("--day-starts", "04:00");
        File.Delete(_box.InArchive("offload-settings.txt"));

        var (exitCode, output) = _box.Offload();
        var (exitCodeWithTime, _) = _box.Offload("--day-starts", "04:00");
        var (laterExitCode, _) = _box.Offload();

        Assert.Equal(2, exitCode);
        Assert.Contains("the time its shooting days start at is not on record yet", output);
        Assert.Contains($"  offload {_box.Card} {_box.Archive} --day-starts 04:00", output);
        Assert.Equal(0, exitCodeWithTime);
        Assert.Equal(0, laterExitCode);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_start_of_day_edited_in_the_settings_file_is_used()
    {
        _box.OnCard("DCIM/MVI_0001.MP4", new DateTime(2026, 6, 14, 5, 0, 0));
        File.WriteAllText(_box.InArchive("offload-settings.txt"), "# mine\n\nday-starts = 5:30\n");

        var (exitCode, _) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(new[] { "2026-06-13/MVI_0001.MP4" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_card_run_again_after_the_start_of_day_was_edited_is_found_under_the_day_it_was_filed()
    {
        _box.OnCard("DCIM/MVI_0001.MP4", new DateTime(2026, 6, 14, 0, 30, 0));
        _box.OnCard("DCIM/MVI_0002.MP4", new DateTime(2026, 6, 14, 9, 0, 0));
        _box.Offload();
        File.WriteAllText(_box.InArchive("offload-settings.txt"), "day-starts 04:00\n");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 files   2 already in the archive", output);
        Assert.Contains($"  {Path.Combine("2026-06-14", "MVI_0001.MP4")}, not 2026-06-13", output);
        Assert.Equal(new[] { "2026-06-14/MVI_0001.MP4", "2026-06-14/MVI_0002.MP4" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_settings_file_that_cannot_be_understood_stops_the_run()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        File.WriteAllText(_box.InArchive("offload-settings.txt"), "day-starts teatime\n");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(2, exitCode);
        Assert.Contains("needs a time of day such as 04:00", output);
        Assert.Empty(_box.ArchiveListing());
    }

    [Fact]
    public void A_run_that_copies_nothing_does_not_settle_the_start_of_day()
    {
        _box.OnCard("MISC/AUTPRINT.MRK", Saturday);

        _box.Offload();

        Assert.False(File.Exists(_box.InArchive("offload-settings.txt")));
    }

    [Fact]
    public void A_clock_correction_files_pictures_and_clips_by_the_real_time()
    {
        var evening = new DateTime(2026, 6, 13, 22, 50, 0);
        var lateEvening = new DateTime(2026, 6, 13, 23, 23, 0);
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(evening));
        _box.OnCard("DCIM/IMG_0002.CR2", Sunday, Sandbox.RawTakenAt(lateEvening));
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(lateEvening));
        _box.OnCard("DCIM/MVI_0003.MP4", lateEvening);

        var (exitCode, output) = _box.Offload("--clock", "+1:00");

        Assert.Equal(0, exitCode);
        Assert.Contains($"Card     {_box.Card} (camera clock corrected by +1:00)", output);
        Assert.Contains("from 2 shooting days", output);
        Assert.DoesNotContain("second cop", output);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001.JPG", "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG", "2026-06-14/MVI_0003.MP4" },
            _box.ArchiveListing());
        Assert.Equal(lateEvening, File.GetLastWriteTime(_box.InArchive("2026-06-14", "MVI_0003.MP4")));
    }

    [Theory]
    [InlineData("-0:40", "04:00", "2026-06-13")] // 04:20 on a clock forty minutes fast was 03:40, still the evening before
    [InlineData("+0:00", "04:00", "2026-06-14")]
    [InlineData("-05:00", "00:00", "2026-06-13")]
    public void A_clock_correction_works_in_either_direction_and_with_the_start_of_day(string correction, string dayStarts, string folder)
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(new DateTime(2026, 6, 14, 4, 20, 0)));

        var (exitCode, _) = _box.Offload("--clock", correction, "--day-starts", dayStarts);

        Assert.Equal(0, exitCode);
        Assert.Equal(new[] { $"{folder}/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void Pictures_an_earlier_run_filed_by_the_uncorrected_clock_are_named_as_second_copies()
    {
        var evening = new DateTime(2026, 6, 13, 22, 50, 0);
        var lateEvening = new DateTime(2026, 6, 13, 23, 23, 0);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0002.JPG"), Saturday, new byte[] { 1, 2, 3 });
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(evening));
        var raw = _box.OnCard("DCIM/IMG_0002.CR2", Sunday, Sandbox.RawTakenAt(lateEvening));
        var jpeg = _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(lateEvening));
        _box.Offload("--day-starts", "00:00");

        var (exitCode, output) = _box.Offload("--clock", "+1:00");
        var (_, laterOutput) = _box.Offload("--clock", "+1:00");

        var secondCopies = string.Join(Environment.NewLine, new[]
        {
            "Filed by the corrected clock, but also still in the folder of the day the camera's own clock gave (2 files):",
            $"  {Path.Combine("2026-06-13", "IMG_0002-2.CR2")} is a second copy of {Path.Combine("2026-06-14", "IMG_0002.CR2")}",
            $"  {Path.Combine("2026-06-13", "IMG_0002-2.JPG")} is a second copy of {Path.Combine("2026-06-14", "IMG_0002.JPG")}",
            "An earlier run without this --clock put them there. offload never deletes from the archive; delete the second copies yourself.",
            "",
            "SAFE TO FORMAT. All 3 files are in the archive",
        });
        Assert.Equal(0, exitCode);
        Assert.Contains("  2026-06-13    1 file   1 already in the archive", output);
        Assert.Contains("  2026-06-14   2 files   2 copied", output);
        Assert.Contains(secondCopies, output);
        Assert.Contains("  2026-06-14   2 files   2 already in the archive", laterOutput);
        Assert.Contains(secondCopies, laterOutput);
        Assert.Equal(raw, File.ReadAllBytes(_box.InArchive("2026-06-14", "IMG_0002.CR2")));
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-14", "IMG_0002.JPG")));
        Assert.Equal(raw, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0002-2.CR2")));

        File.Delete(_box.InArchive("2026-06-13", "IMG_0002-2.CR2"));
        File.Delete(_box.InArchive("2026-06-13", "IMG_0002-2.JPG"));
        var (exitCodeOnceTidied, outputOnceTidied) = _box.Offload("--clock", "+1:00");

        Assert.Equal(0, exitCodeOnceTidied);
        Assert.DoesNotContain("second cop", outputOnceTidied);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", outputOnceTidied);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001.JPG", "2026-06-13/IMG_0002.JPG", "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG" },
            _box.ArchiveListing());
    }

    [Fact]
    public void A_run_without_the_correction_finds_the_pictures_where_the_corrected_run_filed_them()
    {
        var evening = new DateTime(2026, 6, 13, 22, 50, 0);
        var lateEvening = new DateTime(2026, 6, 13, 23, 23, 0);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0002.CR3"), Saturday, Sandbox.RawTakenAt(Saturday, R6));
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday, Sandbox.JpegTakenAt(evening, FiveD));
        _box.OnCard("DCIM/IMG_0002.CR2", Sunday, Sandbox.RawTakenAt(lateEvening, FiveD));
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(lateEvening, FiveD));
        _box.OnCard("DCIM/MVI_0003.MP4", lateEvening);
        _box.Offload("--clock", "+1:00", "--day-starts", "00:00");
        var filed = _box.ArchiveListing();

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains(
            string.Join(Environment.NewLine, new[]
            {
                "  2026-06-13    1 file   1 already in the archive",
                "  2026-06-14   3 files   3 already in the archive",
                "",
                "Found in the folder of a neighbouring day, where an earlier run filed them, and left there (3 files):",
                $"  {Path.Combine("2026-06-14", "IMG_0002.CR2")}, not 2026-06-13",
                $"  {Path.Combine("2026-06-14", "IMG_0002.JPG")}, not 2026-06-13",
                $"  {Path.Combine("2026-06-14", "MVI_0003.MP4")}, not 2026-06-13",
                "By the camera's own clock they belong under the other day. If that run was given --clock, give it on every run of this card.",
                "",
                "SAFE TO FORMAT. All 4 files are in the archive",
            }),
            output);
        Assert.DoesNotContain("different name", output);
        Assert.Equal(filed, _box.ArchiveListing());
        Assert.Equal(
            new[]
            {
                "2026-06-13/IMG_0001.JPG", "2026-06-13/IMG_0002.CR3", "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG",
                "2026-06-14/MVI_0003.MP4",
            },
            filed);
    }

    [Fact]
    public void A_file_missing_from_a_shot_filed_under_a_neighbouring_day_goes_back_beside_the_rest_of_it()
    {
        var lateEvening = new DateTime(2026, 6, 13, 23, 23, 0);
        _box.OnCard("DCIM/IMG_0002.CR2", Sunday, Sandbox.RawTakenAt(lateEvening));
        var jpeg = _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(lateEvening));
        _box.Offload("--clock", "+1:00");
        File.Delete(_box.InArchive("2026-06-14", "IMG_0002.JPG"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("  2026-06-14   2 files   1 copied, 1 already in the archive", output);
        Assert.Contains(
            $"  {Path.Combine("2026-06-14", "IMG_0002.JPG")} was missing from the archive. It has been copied from this card again.",
            output);
        Assert.Equal(new[] { "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG" }, _box.ArchiveListing());
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-14", "IMG_0002.JPG")));
    }

    [Fact]
    public void Pictures_filed_under_two_days_are_named_by_a_run_without_the_correction_and_not_put_back_once_tidied()
    {
        var lateEvening = new DateTime(2026, 6, 13, 23, 23, 0);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0002.CR3"), Saturday, Sandbox.RawTakenAt(Saturday, R6));
        _box.OnCard("DCIM/IMG_0002.CR2", Sunday, Sandbox.RawTakenAt(lateEvening, FiveD));
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday, Sandbox.JpegTakenAt(lateEvening, FiveD));
        _box.Offload("--day-starts", "00:00");
        _box.Offload("--clock", "+1:00");
        var underBothDays = new[]
        {
            "2026-06-13/IMG_0002-2.CR2", "2026-06-13/IMG_0002-2.JPG", "2026-06-13/IMG_0002.CR3",
            "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG",
        };
        Assert.Equal(underBothDays, _box.ArchiveListing());

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("  2026-06-13   2 files   2 already in the archive", output);
        Assert.Contains(
            string.Join(Environment.NewLine, new[]
            {
                "In the archive twice, under two days (2 files):",
                $"  {Path.Combine("2026-06-13", "IMG_0002-2.CR2")} and {Path.Combine("2026-06-14", "IMG_0002.CR2")} are the same file",
                $"  {Path.Combine("2026-06-13", "IMG_0002-2.JPG")} and {Path.Combine("2026-06-14", "IMG_0002.JPG")} are the same file",
                "Runs of this card with and without --clock file pictures taken near the change of day under different days. " +
                "offload never deletes from the archive; delete the copies under the wrong day yourself.",
                "",
                "SAFE TO FORMAT.",
            }),
            output);
        Assert.Equal(underBothDays, _box.ArchiveListing());

        File.Delete(_box.InArchive("2026-06-13", "IMG_0002-2.CR2"));
        File.Delete(_box.InArchive("2026-06-13", "IMG_0002-2.JPG"));
        var (exitCodeOnceTidied, outputOnceTidied) = _box.Offload();

        Assert.Equal(0, exitCodeOnceTidied);
        Assert.Contains("  2026-06-14   2 files   2 already in the archive", outputOnceTidied);
        Assert.Contains("Found in the folder of a neighbouring day", outputOnceTidied);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", outputOnceTidied);
        Assert.DoesNotContain("twice", outputOnceTidied);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0002.CR3", "2026-06-14/IMG_0002.CR2", "2026-06-14/IMG_0002.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_different_picture_with_the_same_name_under_a_neighbouring_day_does_not_stand_in_for_the_cards()
    {
        var otherPicture = Sandbox.Put(_box.InArchive("2026-06-14", "IMG_0002.JPG"), Sunday, new byte[5000]);
        var onCard = _box.OnCard("DCIM/IMG_0002.JPG", Saturday, size: 5000);

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Contains("  2026-06-13   1 file   1 copied", output);
        Assert.DoesNotContain("neighbouring day", output);
        Assert.DoesNotContain("twice", output);
        Assert.Equal(onCard, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0002.JPG")));
        Assert.Equal(otherPicture, File.ReadAllBytes(_box.InArchive("2026-06-14", "IMG_0002.JPG")));
    }

    [Theory]
    [InlineData("1:00")]
    [InlineData("+1")]
    [InlineData("+24:00")]
    [InlineData("an hour")]
    public void A_clock_correction_without_a_direction_or_a_time_is_refused(string correction)
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);

        var (exitCode, output) = _box.Offload("--clock", correction);

        Assert.Equal(2, exitCode);
        Assert.Contains("--clock needs how far the camera's clock was off, with a + or - in front", output);
        Assert.Contains("offload --help", output);
        Assert.Empty(_box.ArchiveListing());
    }

    [Fact]
    public void Running_again_copies_nothing_and_still_checks_everything()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.Offload();

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 already in the archive", output);
        Assert.DoesNotContain("copied", output);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Contains("SAFE TO FORMAT", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0002.CR3" }, _box.ArchiveListing());
    }

    [Fact]
    public void Each_day_folder_gets_a_checksum_list_that_sha256sum_can_check()
    {
        var first = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var second = _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        var third = _box.OnCard("DCIM/IMG_0003.CR3", Sunday);

        _box.Offload();

        Assert.Equal(
            new[] { $"{Sha256(first)}  IMG_0001.CR3", $"{Sha256(second)}  IMG_0002.CR3" },
            File.ReadAllLines(_box.InArchive("2026-06-13", "checksums.sha256")));
        Assert.Equal(
            new[] { $"{Sha256(third)}  IMG_0003.CR3" },
            File.ReadAllLines(_box.InArchive("2026-06-14", "checksums.sha256")));
    }

    [Fact]
    public void Files_archived_without_a_checksum_are_added_to_the_list_once_proven()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.Offload();
        var list = _box.InArchive("2026-06-13", "checksums.sha256");
        File.Delete(list);

        _box.Offload();
        _box.Offload();

        Assert.Equal(new[] { $"{Sha256(onCard)}  IMG_0001.CR3" }, File.ReadAllLines(list));
    }

    [Fact]
    public void A_file_that_changed_in_the_archive_is_named_along_with_where_the_good_copy_is()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.Offload();
        var archived = _box.InArchive("2026-06-13", "IMG_0001.CR3");
        var damaged = (byte[])onCard.Clone();
        damaged[2500] ^= 1;
        File.WriteAllBytes(archived, damaged);

        var (exitCode, output) = _box.Offload();
        var (laterExitCode, laterOutput) = _box.Offload();

        var warning =
            "CHECK YOUR ARCHIVE. 1 file in it is not as it should be:" + Environment.NewLine +
            $"  {Path.Combine("2026-06-13", "IMG_0001.CR3")} has changed since it was copied from this card. " +
            "Unless you edited it yourself, it has gone bad. A good copy from the card is beside it as IMG_0001-2.CR3.";
        Assert.Equal(0, exitCode);
        Assert.Contains(warning, output);
        Assert.Contains("1 copied, 1 already in the archive", output);
        Assert.Contains("SAFE TO FORMAT", output);
        Assert.Equal(0, laterExitCode);
        Assert.Contains(warning, laterOutput);
        Assert.Contains("2 already in the archive", laterOutput);
        Assert.Equal(damaged, File.ReadAllBytes(archived));
        Assert.Equal(onCard, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001-2.CR3")));
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001-2.CR3", "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0002.CR3" },
            _box.ArchiveListing());
    }

    [Fact]
    public void A_file_that_was_cut_short_in_the_archive_is_named_too()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.Offload();
        File.WriteAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3"), onCard[..3000]);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains($"{Path.Combine("2026-06-13", "IMG_0001.CR3")} has changed since it was copied from this card.", output);
        Assert.Contains("beside it as IMG_0001-2.CR3.", output);
    }

    [Fact]
    public void A_changed_file_archived_before_checksums_were_kept_is_named_as_a_likely_bad_copy()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "checksums.sha256"));
        var damaged = (byte[])onCard.Clone();
        damaged[2500] ^= 1;
        File.WriteAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3"), damaged);

        var (exitCode, output) = _box.Offload();
        var (_, laterOutput) = _box.Offload();

        var warning =
            $"  {Path.Combine("2026-06-13", "IMG_0001.CR3")} has the same name and size as a file on this card but " +
            "different contents, and no checksum was recorded for it. If it was copied from this card, it has gone bad. " +
            "The card's file is beside it as IMG_0001-2.CR3.";
        Assert.Equal(0, exitCode);
        Assert.Contains("CHECK YOUR ARCHIVE. 1 file in it is not as it should be:", output);
        Assert.Contains(warning, output);
        Assert.Contains(warning, laterOutput);
        Assert.Equal(new[] { "2026-06-13/IMG_0001-2.CR3", "2026-06-13/IMG_0001.CR3" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_picture_missing_from_the_archive_is_named_and_put_back()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.Offload();
        var archived = _box.InArchive("2026-06-13", "IMG_0001.CR3");
        File.Delete(archived);

        var (exitCode, output) = _box.Offload();
        var (_, laterOutput) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains(
            "CHECK YOUR ARCHIVE. 1 file in it is not as it should be:" + Environment.NewLine +
            $"  {Path.Combine("2026-06-13", "IMG_0001.CR3")} was missing from the archive. It has been copied from this card again." +
            Environment.NewLine,
            output);
        Assert.Contains("1 copied, 1 already in the archive", output);
        Assert.Contains("SAFE TO FORMAT", output);
        Assert.Equal(onCard, File.ReadAllBytes(archived));
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", laterOutput);
        Assert.Equal(2, File.ReadAllLines(_box.InArchive("2026-06-13", "checksums.sha256")).Length);
    }

    [Fact]
    public void A_missing_picture_from_another_card_is_named_and_its_name_is_kept_for_it()
    {
        var firstCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday);
        _box.Offload();
        _box.NextCard();
        var secondCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday);
        _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "DSC00001.ARW"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains(
            $"  {Path.Combine("2026-06-13", "DSC00001.ARW")} is missing from the archive. It was a different picture " +
            "from the one with this name on the card, so this card cannot put it back.",
            output);
        Assert.Contains("1 already in the archive", output);
        Assert.Equal(new[] { "2026-06-13/DSC00001-2.ARW" }, _box.ArchiveListing());

        _box.NextCard();
        _box.OnCard("DCIM/DSC00001.ARW", Saturday, firstCamera);
        var (_, firstCardOutput) = _box.Offload();

        Assert.Contains("was missing from the archive. It has been copied from this card again.", firstCardOutput);
        Assert.Equal(firstCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "DSC00001.ARW")));
        Assert.Equal(secondCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "DSC00001-2.ARW")));
        Assert.Equal(new[] { "2026-06-13/DSC00001-2.ARW", "2026-06-13/DSC00001.ARW" }, _box.ArchiveListing());
    }

    [Fact]
    public void Tidying_up_after_a_bad_copy_does_not_leave_a_picture_looking_missing()
    {
        var firstCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday);
        _box.Offload();
        var archived = _box.InArchive("2026-06-13", "DSC00001.ARW");
        File.WriteAllBytes(archived, firstCamera[..^1]);
        _box.Offload();
        File.Move(_box.InArchive("2026-06-13", "DSC00001-2.ARW"), archived, overwrite: true);
        _box.NextCard();
        var secondCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Equal(firstCamera, File.ReadAllBytes(archived));
        Assert.Equal(secondCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "DSC00001-2.ARW")));
    }

    [Fact]
    public void A_missing_raw_whose_JPEG_has_changed_is_named_with_where_the_cards_file_went()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var jpeg = _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "IMG_0001.CR3"));
        File.WriteAllBytes(_box.InArchive("2026-06-13", "IMG_0001.JPG"), jpeg[..^1]);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("CHECK YOUR ARCHIVE. 2 files in it are not as they should be:", output);
        Assert.Contains(
            $"  {Path.Combine("2026-06-13", "IMG_0001.CR3")} was missing from the archive. " +
            "The card's file is now in the archive as IMG_0001-2.CR3.",
            output);
        Assert.Contains("A good copy from the card is beside it as IMG_0001-2.JPG.", output);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001-2.CR3", "2026-06-13/IMG_0001-2.JPG", "2026-06-13/IMG_0001.JPG" },
            _box.ArchiveListing());
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(4000)]
    public void A_sound_picture_from_another_card_with_the_same_name_raises_no_alarm(int sizeOnSecondCard)
    {
        var firstCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday, size: 5000);
        _box.Offload();
        _box.NextCard();
        var secondCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday, sizeOnSecondCard);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Contains("SAFE TO FORMAT", output);
        Assert.Equal(firstCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "DSC00001.ARW")));
        Assert.Equal(secondCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "DSC00001-2.ARW")));
    }

    [Fact]
    public void A_changed_file_from_another_card_is_named_even_though_this_card_cannot_replace_it()
    {
        var firstCamera = _box.OnCard("DCIM/DSC00001.ARW", Saturday);
        _box.Offload();
        File.WriteAllBytes(_box.InArchive("2026-06-13", "DSC00001.ARW"), firstCamera[..^1]);
        _box.NextCard();
        _box.OnCard("DCIM/DSC00001.ARW", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("CHECK YOUR ARCHIVE. 1 file in it is not as it should be:", output);
        Assert.Contains(
            $"  {Path.Combine("2026-06-13", "DSC00001.ARW")} has changed since it was copied into the archive. " +
            "Unless you edited it yourself, it has gone bad. It was a different picture from the one with this name " +
            "on the card, so this card cannot replace it.",
            output);
        Assert.DoesNotContain("beside it", output);
        Assert.Equal(new[] { "2026-06-13/DSC00001-2.ARW", "2026-06-13/DSC00001.ARW" }, _box.ArchiveListing());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void An_archive_file_that_cannot_be_read_is_named_and_the_card_file_is_stored_beside_it()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.Offload();
        Sandbox.MakeUnreadableAt(_box.InArchive("2026-06-13", "IMG_0001.CR3"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("CHECK YOUR ARCHIVE. 1 file in it is not as it should be:", output);
        Assert.Contains($"  {Path.Combine("2026-06-13", "IMG_0001.CR3")} could not be read (", output);
        Assert.Contains("The card's file is beside it as IMG_0001-2.CR3.", output);
        Assert.Equal(onCard, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001-2.CR3")));
    }

    [Fact]
    public void A_different_picture_with_the_same_name_is_kept_beside_the_first_and_pairs_stay_together()
    {
        var otherCamera = Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0001.CR3"), Saturday, new byte[] { 1, 2, 3 });
        var raw = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var jpeg = _box.OnCard("DCIM/IMG_0001.JPG", Saturday);

        var (exitCode, _) = _box.Offload("--day-starts", "00:00");
        var (secondExitCode, secondOutput) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(0, secondExitCode);
        Assert.Contains("2 already in the archive", secondOutput);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001-2.CR3", "2026-06-13/IMG_0001-2.JPG", "2026-06-13/IMG_0001.CR3" },
            _box.ArchiveListing());
        Assert.Equal(otherCamera, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(raw, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001-2.CR3")));
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001-2.JPG")));
    }

    [Fact]
    public void A_second_bodys_frame_is_not_put_beside_the_first_bodys_raw_only_frame_of_the_same_number()
    {
        var later = Saturday.AddMinutes(10);
        _box.OnCard("DCIM/100CANON/IMG_0108.CR3", Saturday, Sandbox.RawTakenAt(Saturday, R6));
        _box.OnCard("DCIM/100CANON/IMG_0108.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, R6));
        var rawOnly = _box.OnCard("DCIM/100CANON/IMG_0109.CR3", Saturday, Sandbox.RawTakenAt(Saturday.AddSeconds(1), R6));
        _box.Offload();
        _box.NextCard();
        _box.OnCard("DCIM/100EOS5D/IMG_0108.CR2", later, Sandbox.RawTakenAt(later, FiveD));
        _box.OnCard("DCIM/100EOS5D/IMG_0108.JPG", later, Sandbox.JpegTakenAt(later, FiveD));
        var otherRaw = _box.OnCard("DCIM/100EOS5D/IMG_0109.CR2", later, Sandbox.RawTakenAt(later.AddSeconds(1), FiveD));
        var otherJpeg = _box.OnCard("DCIM/100EOS5D/IMG_0109.JPG", later, Sandbox.JpegTakenAt(later.AddSeconds(1), FiveD));

        var (exitCode, output) = _box.Offload();
        var (laterExitCode, laterOutput) = _box.Offload();

        var inArchive = new[]
        {
            "2026-06-13/IMG_0108-2.CR2", "2026-06-13/IMG_0108-2.JPG", "2026-06-13/IMG_0108.CR3", "2026-06-13/IMG_0108.JPG",
            "2026-06-13/IMG_0109-2.CR2", "2026-06-13/IMG_0109-2.JPG", "2026-06-13/IMG_0109.CR3",
        };
        Assert.Equal(0, exitCode);
        Assert.Contains("4 files   4 copied", output);
        Assert.Contains("  IMG_0108.CR2 to IMG_0109.CR2 are in 2026-06-13 as IMG_0108-2.CR2 to IMG_0109-2.CR2 (2 files)", output);
        Assert.Contains("  IMG_0108.JPG to IMG_0109.JPG are in 2026-06-13 as IMG_0108-2.JPG to IMG_0109-2.JPG (2 files)", output);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Equal(0, laterExitCode);
        Assert.Contains("4 files   4 already in the archive", laterOutput);
        Assert.Equal(inArchive, _box.ArchiveListing());
        Assert.Equal(rawOnly, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109.CR3")));
        Assert.Equal(otherRaw, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109-2.CR2")));
        Assert.Equal(otherJpeg, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109-2.JPG")));
    }

    [Theory]
    [InlineData(FiveD, null, 0)] // another model, firing in the same second
    [InlineData(R6, "028021000135", 0)] // a second body of the same model
    [InlineData(R6, "028021000042", 90)] // the same body, numbering from the start again on a fresh card
    [InlineData(null, null, 90)] // a picture that does not say which camera took it
    public void A_file_of_another_kind_with_the_same_number_is_a_different_picture_unless_camera_and_moment_agree(
        string? camera, string? bodyNumber, int secondsLater)
    {
        var jpeg = _box.OnCard("DCIM/IMG_0109.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, R6, "028021000042"));
        _box.Offload();
        _box.NextCard();
        var taken = Saturday.AddSeconds(secondsLater);
        var raw = _box.OnCard("DCIM/IMG_0109.CR3", taken, Sandbox.RawTakenAt(taken, camera, bodyNumber));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("  IMG_0109.CR3 is in 2026-06-13 as IMG_0109-2.CR3", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0109-2.CR3", "2026-06-13/IMG_0109.JPG" }, _box.ArchiveListing());
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109.JPG")));
        Assert.Equal(raw, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109-2.CR3")));
    }

    [Fact]
    public void Clips_and_pictures_that_say_nothing_about_themselves_do_not_share_a_number_across_cards()
    {
        _box.OnCard("DCIM/MVI_0109.MP4", Saturday);
        _box.OnCard("DCIM/IMG_0110.CR3", Saturday);
        _box.Offload();
        _box.NextCard();
        _box.OnCard("DCIM/MVI_0109.MOV", Saturday);
        _box.OnCard("DCIM/IMG_0110.JPG", Saturday);

        var (exitCode, _) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(
            new[]
            {
                "2026-06-13/IMG_0110-2.JPG", "2026-06-13/IMG_0110.CR3", "2026-06-13/MVI_0109-2.MOV", "2026-06-13/MVI_0109.MP4",
            },
            _box.ArchiveListing());
    }

    [Fact]
    public void The_JPEGs_of_a_camera_that_writes_raw_and_JPEG_to_separate_cards_join_their_raw_files()
    {
        _box.OnCard("DCIM/100CANON/IMG_0109.CR3", Saturday, Sandbox.RawTakenAt(Saturday, R6, "028021000042"));
        _box.OnCard("DCIM/100CANON/IMG_0110.CR3", Saturday, Sandbox.RawTakenAt(Saturday.AddSeconds(1), R6, "028021000042"));
        _box.Offload();
        _box.NextCard();
        _box.OnCard("DCIM/100CANON/IMG_0109.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, R6, "028021000042"));
        _box.OnCard("DCIM/100CANON/IMG_0110.JPG", Saturday, Sandbox.JpegTakenAt(Saturday.AddSeconds(1), R6, "028021000042"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 files   2 copied", output);
        Assert.DoesNotContain("different name", output);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0109.CR3", "2026-06-13/IMG_0109.JPG", "2026-06-13/IMG_0110.CR3", "2026-06-13/IMG_0110.JPG" },
            _box.ArchiveListing());
    }

    [Fact]
    public void Frames_of_two_bodies_already_sharing_a_number_stay_as_they_are_and_can_be_parted_by_hand()
    {
        // What an earlier version left: the second body's raw and JPEG beside the first body's raw-only frame.
        var later = Saturday.AddMinutes(10);
        var firstBody = Sandbox.RawTakenAt(Saturday, R6);
        var secondRaw = Sandbox.RawTakenAt(later, FiveD);
        var secondJpeg = Sandbox.JpegTakenAt(later, FiveD);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0109.CR3"), Saturday, firstBody);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0109.CR2"), later, secondRaw);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0109.JPG"), later, secondJpeg);

        void FirstBodysCard()
        {
            _box.NextCard();
            _box.OnCard("DCIM/IMG_0109.CR3", Saturday, firstBody);
        }

        void SecondBodysCard()
        {
            _box.NextCard();
            _box.OnCard("DCIM/IMG_0109.CR2", later, secondRaw);
            _box.OnCard("DCIM/IMG_0109.JPG", later, secondJpeg);
        }

        FirstBodysCard();
        var (_, firstOutput) = _box.Offload("--day-starts", "00:00");
        SecondBodysCard();
        var (_, secondOutput) = _box.Offload();

        Assert.Contains("1 file   1 already in the archive", firstOutput);
        Assert.Contains("2 files   2 already in the archive", secondOutput);
        Assert.DoesNotContain("different name", firstOutput + secondOutput);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0109.CR2", "2026-06-13/IMG_0109.CR3", "2026-06-13/IMG_0109.JPG" }, _box.ArchiveListing());

        File.Move(_box.InArchive("2026-06-13", "IMG_0109.CR2"), _box.InArchive("2026-06-13", "IMG_0109-2.CR2"));
        File.Move(_box.InArchive("2026-06-13", "IMG_0109.JPG"), _box.InArchive("2026-06-13", "IMG_0109-2.JPG"));
        var (exitCode, partedOutput) = _box.Offload();
        FirstBodysCard();
        var (_, firstOutputAgain) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 files   2 already in the archive", partedOutput);
        Assert.Contains("  IMG_0109.CR2 is in 2026-06-13 as IMG_0109-2.CR2", partedOutput);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", partedOutput);
        Assert.Contains("1 file   1 already in the archive", firstOutputAgain);
        Assert.DoesNotContain("different name", firstOutputAgain);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0109-2.CR2", "2026-06-13/IMG_0109-2.JPG", "2026-06-13/IMG_0109.CR3" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_frame_stored_under_another_name_is_not_copied_again_once_the_frame_it_made_way_for_is_deleted()
    {
        _box.OnCard("DCIM/IMG_0109.CR3", Saturday, Sandbox.RawTakenAt(Saturday, R6));
        _box.Offload();
        _box.NextCard();
        var later = Saturday.AddMinutes(10);
        _box.OnCard("DCIM/IMG_0109.CR2", later, Sandbox.RawTakenAt(later, FiveD));
        _box.OnCard("DCIM/IMG_0109.JPG", later, Sandbox.JpegTakenAt(later, FiveD));
        _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "IMG_0109.CR3"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 files   2 already in the archive", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0109-2.CR2", "2026-06-13/IMG_0109-2.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_deleted_JPEG_goes_back_beside_its_raw_file_from_the_other_card_even_when_that_is_gone_too()
    {
        _box.OnCard("DCIM/IMG_0109.CR3", Saturday, Sandbox.RawTakenAt(Saturday, R6));
        _box.Offload();
        _box.NextCard();
        var jpeg = _box.OnCard("DCIM/IMG_0109.JPG", Saturday, Sandbox.JpegTakenAt(Saturday, R6));
        _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "IMG_0109.JPG"));

        var (_, output) = _box.Offload();
        File.Delete(_box.InArchive("2026-06-13", "IMG_0109.JPG"));
        File.Delete(_box.InArchive("2026-06-13", "IMG_0109.CR3"));
        var (_, outputWithBothGone) = _box.Offload();

        var putBack = $"  {Path.Combine("2026-06-13", "IMG_0109.JPG")} was missing from the archive. It has been copied from this card again.";
        Assert.Contains(putBack, output);
        Assert.Contains(putBack, outputWithBothGone);
        Assert.Equal(new[] { "2026-06-13/IMG_0109.JPG" }, _box.ArchiveListing());
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0109.JPG")));
    }

    [Theory]
    [InlineData("2026-06-13 Hartley wedding")]
    [InlineData("2026-06-13_Hartley")]
    [InlineData("2026-06-13-hartley-wedding")]
    public void A_folder_whose_name_starts_with_the_date_is_that_days_folder(string folder)
    {
        var dragged = _box.OnCard("DCIM/100CANON/IMG_0001.JPG", Saturday);
        var fresh = _box.OnCard("DCIM/100CANON/IMG_0002.JPG", Saturday);
        _box.OnCard("DCIM/100CANON/IMG_0003.JPG", Sunday);
        Sandbox.Put(_box.InArchive(folder, "IMG_0001.JPG"), Saturday, dragged);

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Contains(
            $"  {folder}   2 files   1 copied, 1 already in the archive" + Environment.NewLine +
            $"  {"2026-06-14".PadRight(folder.Length)}    1 file   1 copied" + Environment.NewLine,
            output);
        Assert.Contains("SAFE TO FORMAT", output);
        Assert.Equal(
            new[] { "2026-06-14/IMG_0003.JPG", $"{folder}/IMG_0001.JPG", $"{folder}/IMG_0002.JPG" }.Order(StringComparer.Ordinal),
            _box.ArchiveListing());
        Assert.Equal(fresh, File.ReadAllBytes(_box.InArchive(folder, "IMG_0002.JPG")));
        Assert.Equal(2, File.ReadAllLines(_box.InArchive(folder, "checksums.sha256")).Length);
    }

    [Fact]
    public void A_day_folder_given_a_longer_name_afterwards_is_still_that_days_folder()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.Offload();
        Directory.Move(_box.InArchive("2026-06-13"), _box.InArchive("2026-06-13 Hartley wedding"));
        _box.OnCard("DCIM/IMG_0002.JPG", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("1 copied, 1 already in the archive", output);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Equal(
            new[] { "2026-06-13 Hartley wedding/IMG_0001.JPG", "2026-06-13 Hartley wedding/IMG_0002.JPG" },
            _box.ArchiveListing());
    }

    [Fact]
    public void A_cards_folder_dragged_into_the_day_folder_by_hand_is_recognised_and_nothing_is_copied_again()
    {
        const string Wedding = "2026-06-13 Hartley wedding";
        var raw = _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        var jpeg = _box.OnCard("DCIM/100CANON/IMG_0001.JPG", Saturday);
        var second = _box.OnCard("DCIM/100CANON/IMG_0002.JPG", Saturday);
        Sandbox.Put(_box.InArchive(Wedding, "100CANON", "IMG_0001.CR3"), Saturday, raw);
        Sandbox.Put(_box.InArchive(Wedding, "100CANON", "IMG_0001.JPG"), Saturday, jpeg);
        Sandbox.Put(_box.InArchive(Wedding, "100CANON", "IMG_0002.JPG"), Saturday, second);

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                $"  {Wedding}   3 files   3 already in the archive",
                "",
                "Already in the archive in a folder inside the day's folder, so not copied again (3 files):",
                $"  {Path.Combine(Wedding, "100CANON")}: 3 files",
                "",
                "SAFE TO FORMAT. All 3 files are in the archive, read back from there and matched against the card.",
                ""),
            output);
        Assert.Equal(
            new[] { $"{Wedding}/100CANON/IMG_0001.CR3", $"{Wedding}/100CANON/IMG_0001.JPG", $"{Wedding}/100CANON/IMG_0002.JPG" },
            _box.ArchiveListing());
        Assert.Equal(
            new[]
            {
                $"{Sha256(raw)}  100CANON/IMG_0001.CR3",
                $"{Sha256(jpeg)}  100CANON/IMG_0001.JPG",
                $"{Sha256(second)}  100CANON/IMG_0002.JPG",
            },
            File.ReadAllLines(_box.InArchive(Wedding, ChecksumList.FileName)));
    }

    [Fact]
    public void Pictures_sorted_into_folders_after_they_were_copied_are_neither_missing_nor_copied_again()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0002.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0003.JPG", Saturday);
        _box.Offload();
        Directory.CreateDirectory(_box.InArchive("2026-06-13", "selects", "album"));
        File.Move(_box.InArchive("2026-06-13", "IMG_0001.JPG"), _box.InArchive("2026-06-13", "selects", "IMG_0001.JPG"));
        File.Move(_box.InArchive("2026-06-13", "IMG_0002.JPG"), _box.InArchive("2026-06-13", "selects", "album", "IMG_0002.JPG"));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("3 files   3 already in the archive", output);
        Assert.Contains(
            "so not copied again (2 files):" + Environment.NewLine +
            $"  {Path.Combine("2026-06-13", "selects")}: 1 file" + Environment.NewLine +
            $"  {Path.Combine("2026-06-13", "selects", "album")}: 1 file" + Environment.NewLine,
            output);
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output);
        Assert.Contains("SAFE TO FORMAT. All 3 files are in the archive", output);
        Assert.Equal(
            new[] { "2026-06-13/IMG_0003.JPG", "2026-06-13/selects/IMG_0001.JPG", "2026-06-13/selects/album/IMG_0002.JPG" },
            _box.ArchiveListing());
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(4000)]
    public void A_different_picture_with_the_same_name_in_a_folder_inside_does_not_stand_in_for_the_cards(int sizeInside)
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        var inside = new byte[sizeInside];
        new Random(99).NextBytes(inside);
        Sandbox.Put(_box.InArchive("2026-06-13", "second camera", "IMG_0001.JPG"), Saturday, inside);

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Contains("1 file   1 copied", output);
        Assert.DoesNotContain("not copied again", output);
        Assert.Equal(onCard, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001.JPG")));
        Assert.Equal(inside, File.ReadAllBytes(_box.InArchive("2026-06-13", "second camera", "IMG_0001.JPG")));
    }

    [Fact]
    public void A_picture_in_a_folder_inside_is_found_even_when_another_picture_has_its_name_in_the_day_folder()
    {
        var onCard = _box.OnCard("DCIM/100CANON/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/100CANON/IMG_0002.JPG", Saturday);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0001.JPG"), Saturday, new byte[] { 1, 2, 3 });
        Sandbox.Put(_box.InArchive("2026-06-13", "100CANON", "IMG_0001.JPG"), Saturday, onCard);

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Contains("2 files   1 copied, 1 already in the archive", output);
        Assert.Contains($"  {Path.Combine("2026-06-13", "100CANON")}: 1 file", output);
        Assert.DoesNotContain("different name", output);
        Assert.Equal(
            new[] { "2026-06-13/100CANON/IMG_0001.JPG", "2026-06-13/IMG_0001.JPG", "2026-06-13/IMG_0002.JPG" },
            _box.ArchiveListing());
    }

    [Fact]
    public void Pictures_in_a_folder_inside_the_day_folder_need_no_room_on_the_archive_drive()
    {
        var first = _box.OnCard("DCIM/100CANON/IMG_0001.JPG", Saturday, size: 7000);
        _box.OnCard("DCIM/100CANON/IMG_0002.JPG", Saturday, size: 3000);
        Sandbox.Put(_box.InArchive("2026-06-13 Hartley wedding", "100CANON", "IMG_0001.JPG"), Saturday, first);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);

        var needed = Program.BytesStillToCopy(_box.Archive, DayFolders.Read(_box.Archive), card);

        Assert.Equal(3000, needed);
    }

    [Fact]
    public void Two_folders_starting_with_the_same_date_stop_the_run_before_anything_is_copied()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday);
        Directory.CreateDirectory(_box.InArchive("2026-06-13"));
        Directory.CreateDirectory(_box.InArchive("2026-06-13 Hartley wedding"));

        var (exitCode, output) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(2, exitCode);
        Assert.Contains(
            "Stopped before copying anything. More than one folder in the archive starts with the same date, " +
            "so offload cannot tell which one that day's pictures belong in:\n" +
            "  2026-06-13\n" +
            "  2026-06-13 Hartley wedding\n" +
            "Keep one folder per day",
            output);
        Assert.Empty(_box.ArchiveListing());
        Assert.False(Directory.Exists(_box.InArchive("2026-06-14")));
        Assert.False(File.Exists(_box.InArchive("offload-settings.txt")));
    }

    [Theory]
    [InlineData("2026-06-130")]
    [InlineData("Hartley 2026-06-13")]
    [InlineData("2026-13-06 Hartley")]
    public void A_folder_whose_name_does_not_start_with_the_date_is_left_out_of_it(string folder)
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        Directory.CreateDirectory(_box.InArchive(folder));

        var (exitCode, _) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void Pictures_stored_under_another_name_are_listed_with_both_names()
    {
        foreach (var number in new[] { 1, 2, 3, 5, 9 })
            _box.OnCard($"DCIM/100CANON/IMG_{number:0000}.JPG", Saturday);
        _box.Offload();
        _box.NextCard();
        foreach (var number in new[] { 1, 2, 3, 4, 5 })
            _box.OnCard($"DCIM/100CANON/IMG_{number:0000}.JPG", Saturday);
        _box.OnCard("DCIM/100CANON/IMG_0009.JPG", Sunday);

        var (exitCode, output) = _box.Offload();
        var (_, laterOutput) = _box.Offload();

        var renamed = string.Join(Environment.NewLine, new[]
        {
            "",
            "  2026-06-13   5 files   {0}",
            "  2026-06-14    1 file   {1}",
            "",
            "Stored under a different name from the card's, because that name was already taken in the day's folder (4 files):",
            "  IMG_0001.JPG to IMG_0003.JPG are in 2026-06-13 as IMG_0001-2.JPG to IMG_0003-2.JPG (3 files)",
            "  IMG_0005.JPG is in 2026-06-13 as IMG_0005-2.JPG",
            "",
            "SAFE TO FORMAT.",
        });
        Assert.Equal(0, exitCode);
        Assert.Contains(string.Format(renamed, "5 copied", "1 copied"), output);
        Assert.Contains(string.Format(renamed, "5 already in the archive", "1 already in the archive"), laterOutput);
    }

    [Fact]
    public void A_renamed_clip_is_listed_together_with_its_sidecar_and_a_renamed_pair_file_by_file()
    {
        _box.OnCard("CLIP/C0003.MP4", Saturday);
        _box.OnCard("DCIM/IMG_0010.CR3", Saturday);
        _box.Offload();
        _box.NextCard();
        _box.OnCard("CLIP/C0003.MP4", Saturday);
        _box.OnCard("CLIP/C0003M01.XML", Saturday);
        _box.OnCard("DCIM/IMG_0010.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0010.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0011.CR3", Saturday);

        var (_, output) = _box.Offload();

        Assert.Contains(
            string.Join(Environment.NewLine, new[]
            {
                "Stored under a different name from the card's, because that name was already taken in the day's folder (4 files):",
                "  C0003.MP4 is in 2026-06-13 as C0003-2.MP4",
                "  C0003M01.XML is in 2026-06-13 as C0003-2M01.XML",
                "  IMG_0010.CR3 is in 2026-06-13 as IMG_0010-2.CR3",
                "  IMG_0010.JPG is in 2026-06-13 as IMG_0010-2.JPG",
                "",
            }),
            output);
    }

    [Fact]
    public void Two_folders_on_one_card_can_hold_the_same_file_name()
    {
        var before = _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        var after = _box.OnCard("DCIM/101CANON/IMG_0001.CR3", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("2 copied", output);
        Assert.Equal(before, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3")));
        Assert.Equal(after, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001-2.CR3")));
    }

    [Fact]
    public void Sidecars_go_with_their_shot_and_other_files_are_named_as_left_behind()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0001.xmp", Sunday);
        _box.OnCard("CLIP/C0003.MP4", Saturday);
        _box.OnCard("CLIP/C0003M01.XML", Saturday);
        _box.OnCard("MISC/AUTPRINT.MRK", Saturday);
        _box.OnCard("DCIM/._IMG_0001.CR3", Saturday);
        _box.OnCard(".Trashes/501/IMG_0009.JPG", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(
            new[]
            {
                "2026-06-13/C0003.MP4", "2026-06-13/C0003M01.XML", "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0001.xmp",
            },
            _box.ArchiveListing());
        Assert.Contains(Path.Combine("MISC", "AUTPRINT.MRK"), output);
        Assert.Contains("SAFE TO FORMAT, unless you want the 1 file listed above that was not copied.", output);
        Assert.Contains("All 4 other files are in the archive", output);
        Assert.DoesNotContain("._IMG", output);
        Assert.DoesNotContain("Trashes", output);
    }

    [Fact]
    public void The_cameras_own_index_files_are_not_copied_and_do_not_qualify_the_verdict()
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/100CANON/IMG_0002.CR3", Saturday);
        _box.OnCard("DCIM/CANONMSC/M0100.CTG", Saturday);
        _box.OnCard("DCIM/CANONMSC/M0101.CTG", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("Not copying 2 index files that the camera keeps for itself.", output);
        Assert.EndsWith(
            "SAFE TO FORMAT. All 2 files are in the archive, read back from there and matched against the card." + Environment.NewLine,
            output);
        Assert.DoesNotContain("unless", output);
        Assert.DoesNotContain("M0100", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0002.CR3" }, _box.ArchiveListing());
    }

    [Theory]
    [InlineData("DCIM/CANONMSC/M0100.CTG")]
    [InlineData("DCIM/EOSMISC/M0100.CTG")]
    [InlineData("DCIM/NIKON001.DSC")]
    [InlineData("PRIVATE/SONY/SONYCARD.IND")]
    [InlineData("AVF_INFO/AVIN0001.BNP")]
    [InlineData("AVF_INFO/PRV00001.BIN")]
    [InlineData("PRIVATE/M4ROOT/THMBNL/C0001T01.JPG")]
    [InlineData("PRIVATE/M4ROOT/MEDIAPRO.XML")]
    [InlineData("PRIVATE/M4ROOT/STATUS.BIN")]
    public void Index_files_of_the_common_makes_are_recognised(string indexFile)
    {
        _box.OnCard("DCIM/100MEDIA/IMG_0001.JPG", Saturday);
        _box.OnCard(indexFile, Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("Not copying 1 index file that the camera keeps for itself.", output);
        Assert.DoesNotContain("unless", output);
    }

    [Fact]
    public void The_preview_frames_a_Sony_keeps_for_its_clips_stay_on_the_card()
    {
        _box.OnCard("DCIM/100MSDCF/DSC00101.JPG", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001.MP4", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001M01.XML", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0002.MP4", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/THMBNL/C0001T01.JPG", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/THMBNL/C0002T01.JPG", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("Found 4 files to archive", output);
        Assert.Contains("Not copying 2 index files that the camera keeps for itself.", output);
        Assert.Contains("SAFE TO FORMAT. All 4 files are in the archive", output);
        Assert.DoesNotContain("T01", output);
        Assert.Equal(
            new[] { "2026-06-13/C0001.MP4", "2026-06-13/C0001M01.XML", "2026-06-13/C0002.MP4", "2026-06-13/DSC00101.JPG" },
            _box.ArchiveListing());
    }

    [Fact]
    public void A_Sony_card_with_nothing_but_the_cameras_own_files_left_on_it_is_plainly_safe_to_format()
    {
        _box.OnCard("DCIM/100MSDCF/DSC00101.ARW", Saturday);
        _box.OnCard("DCIM/100MSDCF/DSC00101.JPG", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001.MP4", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/C0001M01.XML", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/THMBNL/C0001T01.JPG", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/MEDIAPRO.XML", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/STATUS.BIN", Saturday);
        _box.OnCard("PRIVATE/SONY/SONYCARD.IND", Saturday);
        _box.OnCard("AVF_INFO/AVIN0001.INP", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("Not copying 5 index files that the camera keeps for itself.", output);
        Assert.EndsWith(
            "SAFE TO FORMAT. All 4 files are in the archive, read back from there and matched against the card." + Environment.NewLine,
            output);
        Assert.DoesNotContain("unless", output);
        Assert.DoesNotContain("MEDIAPRO", output);
        Assert.DoesNotContain("STATUS", output);
    }

    [Fact]
    public void Files_with_those_names_anywhere_else_on_a_card_are_still_listed_as_left_behind()
    {
        _box.OnCard("DCIM/100MSDCF/DSC00101.JPG", Saturday);
        _box.OnCard("NOTES/STATUS.BIN", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/CLIP/MEDIAPRO.XML", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Not copying", output);
        Assert.Contains(Path.Combine("NOTES", "STATUS.BIN"), output);
        Assert.Contains(Path.Combine("PRIVATE", "M4ROOT", "CLIP", "MEDIAPRO.XML"), output);
        Assert.Contains("SAFE TO FORMAT, unless you want the 2 files listed above that were not copied.", output);
    }

    [Fact]
    public void Only_the_JPEGs_in_the_preview_folder_itself_are_left_on_the_card()
    {
        _box.OnCard("DCIM/100MSDCF/THMBNL01.JPG", Saturday);
        _box.OnCard("PRIVATE/M4ROOT/THMBNL/C0001T01.MP4", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Not copying", output);
        Assert.Equal(new[] { "2026-06-13/C0001T01.MP4", "2026-06-13/THMBNL01.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void Anything_else_left_behind_still_qualifies_the_verdict_and_is_the_only_thing_listed()
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/CANONMSC/M0100.CTG", Saturday);
        _box.OnCard("NOTES/seating plan.pdf", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("Not copied, because it is not a photo, video or sound file (1 file):", output);
        Assert.Contains(Path.Combine("NOTES", "seating plan.pdf"), output);
        Assert.Contains("SAFE TO FORMAT, unless you want the 1 file listed above that was not copied.", output);
        Assert.DoesNotContain("M0100", output);
    }

    [Fact]
    public void An_empty_picture_on_the_card_is_named_and_the_card_is_not_called_safe_to_format()
    {
        _box.OnCard("DCIM/100EOS5D/IMG_0112.JPG", Saturday);
        _box.OnCard("DCIM/100EOS5D/IMG_0113.CR2", Saturday, Array.Empty<byte>());
        var jpeg = _box.OnCard("DCIM/100EOS5D/IMG_0113.JPG", Saturday);

        var (exitCode, output) = _box.Offload();
        var (laterExitCode, laterOutput) = _box.Offload();

        var verdict = string.Join(Environment.NewLine, new[]
        {
            "",
            "EMPTY ON THE CARD. 1 file has nothing in it (0 bytes), so there was nothing of it to copy:",
            $"  {Path.Combine("DCIM", "100EOS5D", "IMG_0113.CR2")}",
            "The camera did not finish writing a file like this, or the card is damaged. Recovery software can sometimes " +
            "get it back, but only from a card that has not been formatted or written to since.",
            "",
            "DO NOT FORMAT THIS CARD YET. The empty file listed above can only be recovered from the card as it is now.",
            "All 2 other files are in the archive, read back from there and matched against the card.",
            "",
        });
        Assert.Equal(1, exitCode);
        Assert.Contains("Found 2 files to archive", output);
        Assert.Contains("  2026-06-13   2 files   2 copied", output);
        Assert.EndsWith(verdict, output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
        Assert.Equal(1, laterExitCode);
        Assert.Contains("  2026-06-13   2 files   2 already in the archive", laterOutput);
        Assert.EndsWith(verdict, laterOutput);
        Assert.Equal(new[] { "2026-06-13/IMG_0112.JPG", "2026-06-13/IMG_0113.JPG" }, _box.ArchiveListing());
        Assert.Equal(jpeg, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0113.JPG")));
    }

    [Fact]
    public void Empty_clips_are_named_too_and_what_else_was_left_behind_is_still_said()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/MVI_0002.MP4", Saturday, Array.Empty<byte>());
        _box.OnCard("DCIM/IMG_0003.CR3", Saturday, Array.Empty<byte>());
        _box.OnCard("NOTES/seating plan.pdf", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(1, exitCode);
        Assert.Contains("EMPTY ON THE CARD. 2 files have nothing in them (0 bytes), so there was nothing of them to copy:", output);
        Assert.Contains($"  {Path.Combine("DCIM", "MVI_0002.MP4")}", output);
        Assert.Contains($"  {Path.Combine("DCIM", "IMG_0003.CR3")}", output);
        Assert.EndsWith(
            "DO NOT FORMAT THIS CARD YET. The empty files listed above can only be recovered from the card as it is now." +
            Environment.NewLine +
            "The 1 other file is in the archive, read back from there and matched against the card. " +
            "The 1 file listed above that was not copied is not in it." + Environment.NewLine,
            output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_card_holding_nothing_but_an_empty_picture_is_not_passed_off_as_having_no_pictures()
    {
        _box.OnCard("DCIM/IMG_0001.CR2", Saturday, Array.Empty<byte>());

        var (exitCode, output) = _box.Offload();

        Assert.Equal(1, exitCode);
        Assert.DoesNotContain("No photos or videos were found", output);
        Assert.Contains("Found nothing that can be archived.", output);
        Assert.Contains("EMPTY ON THE CARD. 1 file has nothing in it", output);
        Assert.EndsWith(
            "DO NOT FORMAT THIS CARD YET. The empty file listed above can only be recovered from the card as it is now." +
            Environment.NewLine,
            output);
        Assert.Empty(_box.ArchiveListing());
        Assert.False(File.Exists(_box.InArchive("offload-settings.txt")));
    }

    [Fact]
    public void An_empty_file_that_is_not_a_picture_or_clip_raises_no_alarm()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0001.XMP", Saturday, Array.Empty<byte>());
        _box.OnCard("DCIM/CANONMSC/M0100.CTG", Saturday, Array.Empty<byte>());

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Contains("SAFE TO FORMAT. All 2 files are in the archive", output);
        Assert.DoesNotContain("EMPTY", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0001.XMP" }, _box.ArchiveListing());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void An_empty_picture_is_named_alongside_a_file_that_could_not_be_copied()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday, Array.Empty<byte>());
        _box.MakeUnreadable("DCIM/IMG_0001.CR3");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(1, exitCode);
        Assert.Contains("EMPTY ON THE CARD. 1 file has nothing in it", output);
        Assert.Contains("DO NOT FORMAT THIS CARD. 1 item is not safely in the archive:", output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
    }

    [Fact]
    public void A_copy_that_reads_back_differently_is_reported_and_not_kept()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive)
        {
            BeforeReadBack = partial =>
            {
                if (!partial.Contains("IMG_0002"))
                    return;
                using var copy = new FileStream(partial, FileMode.Open, FileAccess.ReadWrite);
                copy.Position = 2500;
                var b = copy.ReadByte();
                copy.Position = 2500;
                copy.WriteByte((byte)(b ^ 0x10));
            },
        };

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(new[] { Outcome.Copied, Outcome.Failed }, results.Select(r => r.Outcome));
        Assert.Contains("DO NOT FORMAT THIS CARD. 1 item is not safely in the archive:", output.ToString());
        Assert.Contains("IMG_0002.CR3: the copy in the archive did not match the card when read back", output.ToString());
        Assert.DoesNotContain("SAFE TO FORMAT", output.ToString());
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3" }, _box.ArchiveListing());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void A_file_that_cannot_be_read_means_do_not_format_but_the_rest_is_still_copied()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.MakeUnreadable("DCIM/IMG_0001.CR3");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(1, exitCode);
        Assert.Contains("DO NOT FORMAT THIS CARD", output);
        Assert.Contains("IMG_0001.CR3", output);
        Assert.Contains("The other 1 file is in the archive and verified.", output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
        Assert.Equal(new[] { "2026-06-13/IMG_0002.CR3" }, _box.ArchiveListing());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void A_folder_that_cannot_be_opened_means_do_not_format()
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/101CANON/IMG_0002.CR3", Saturday);
        _box.MakeUnreadable("DCIM/101CANON");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(1, exitCode);
        Assert.Contains("DO NOT FORMAT THIS CARD", output);
        Assert.Contains("101CANON", output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
    }

    [Fact]
    public void A_half_written_file_from_an_interrupted_run_does_not_get_in_the_way()
    {
        var onCard = _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        Sandbox.Put(_box.InArchive("2026-06-13", "IMG_0001.CR3.partial"), Saturday, new byte[] { 9, 9, 9 });

        var (exitCode, _) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3" }, _box.ArchiveListing());
        Assert.Equal(onCard, File.ReadAllBytes(_box.InArchive("2026-06-13", "IMG_0001.CR3")));
    }

    [Fact]
    public void Stopping_while_the_card_is_still_being_looked_through_says_nothing_was_copied()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Card, _box.Archive }, output, cancel: new CancellationToken(canceled: true));

        Assert.Equal(130, exitCode);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "Stopped before finishing. DO NOT FORMAT THIS CARD.",
                "The card was still being looked through, so nothing had been copied yet.",
                "Run the same command again to carry on; files already in the archive are not copied twice.",
                ""),
            output.ToString());
        Assert.Empty(_box.ArchiveListing());
    }

    [Fact]
    public void Stopping_part_way_through_the_copy_says_how_far_it_got()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0003.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0003.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0004.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0005.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        using var ctrlC = new CancellationTokenSource();
        var archiver = new Archiver(_box.Archive)
        {
            BeforeReadBack = partial =>
            {
                if (partial.Contains("IMG_0003.JPG"))
                    ctrlC.Cancel();
            },
        };

        var results = archiver.Archive(card, ctrlC.Token);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "  2026-06-13   3 files   3 copied",
                "",
                "Stopped before finishing. DO NOT FORMAT THIS CARD.",
                "The copy got through 3 of the card's 6 files: they are in the archive and verified. The other 3 are still to do.",
                "Run the same command again to carry on; files already in the archive are not copied twice.",
                ""),
            output.ToString());
        Assert.Equal(
            new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0002.CR3", "2026-06-13/IMG_0003.CR3" },
            _box.ArchiveListing());
    }

    [Fact]
    public void A_run_stopped_during_the_copy_reports_through_the_program_and_exits_as_interrupted()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        var output = new StringWriter();
        using var ctrlC = new CancellationTokenSource();

        var exitCode = Program.Run(new[] { _box.Card, _box.Archive }, output, new StopsWhenTheCopyShowsProgress(ctrlC), ctrlC.Token);

        Assert.Equal(130, exitCode);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "Found 2 files to archive (10 KB) from 1 shooting day.",
                "",
                "Stopped before finishing. DO NOT FORMAT THIS CARD.",
                "The copy had not got through any of the card's files yet: all 2 are still to do.",
                "Run the same command again to carry on; files already in the archive are not copied twice.",
                ""),
            output.ToString());
        Assert.Empty(_box.ArchiveListing());
    }

    /// <summary>Stands in for the terminal's progress line, and for the Ctrl+C pressed on seeing the copy's first percentage.</summary>
    private sealed class StopsWhenTheCopyShowsProgress(CancellationTokenSource ctrlC) : StringWriter
    {
        public override void Write(string? value)
        {
            if (value?.Contains('%') == true)
                ctrlC.Cancel();
        }
    }

    [Fact]
    public void A_run_started_while_another_is_copying_into_the_archive_waits_its_turn()
    {
        const string Waiting = "Another offload run is copying into this archive. This one starts as soon as that one has finished.";
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        var written = new StringWriter();
        var output = TextWriter.Synchronized(written);
        string Output()
        {
            // The same lock the synchronized writer takes for each write.
            lock (output)
                return written.ToString();
        }

        Task<int> second;

        using (ArchiveTurn.Take(_box.Archive, () => Assert.Fail("Nothing else has the archive yet.")))
        {
            second = Task.Run(() => Program.Run(new[] { _box.Card, _box.Archive }, output));

            Assert.True(SpinWait.SpinUntil(() => Output().Contains(Waiting), TimeSpan.FromSeconds(30)));
            Thread.Sleep(600);
            Assert.False(second.IsCompleted);
            Assert.Empty(_box.ArchiveListing());
            Assert.False(File.Exists(ArchiveSettings.PathIn(_box.Archive)));
        }

        Assert.True(second.Wait(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, second.Result);
        Assert.StartsWith(Waiting + Environment.NewLine + Environment.NewLine + "Card     ", Output());
        Assert.Contains("SAFE TO FORMAT. The 1 file is in the archive", Output());
        Assert.Equal(new[] { "2026-06-13/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_run_stopped_while_it_waits_its_turn_has_touched_nothing()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        var output = new StringWriter();

        using (ArchiveTurn.Take(_box.Archive, () => { }))
        {
            var exitCode = Program.Run(new[] { _box.Card, _box.Archive }, output, cancel: new CancellationToken(canceled: true));

            Assert.Equal(130, exitCode);
        }

        Assert.EndsWith(
            "Stopped while waiting for the other run, before copying anything. DO NOT FORMAT THIS CARD." + Environment.NewLine,
            output.ToString());
        Assert.Empty(_box.ArchiveListing());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void An_archive_that_cannot_be_written_to_is_still_checked_without_waiting_for_anyone()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.Offload();
        Sandbox.MakeUnreadableAt(_box.InArchive(ArchiveTurn.FileName));

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("Another offload run", output);
        Assert.Contains("1 file   1 already in the archive", output);
    }

    /// <summary>Leaves the archive the way a run does that is killed while it is copying this file.</summary>
    private void KilledWhileCopying(string dayFolder, string name, int size = 3000)
    {
        using (var turn = ArchiveTurn.Take(_box.Archive, () => { })!)
            turn.LeaveUnfinished();
        Sandbox.Put(_box.InArchive(dayFolder, name + Archiver.PartialSuffix), Sunday, new byte[size]);
    }

    [Fact]
    public void An_unfinished_copy_left_by_a_run_that_was_killed_is_removed_and_named_by_the_next_run_of_any_card()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday);
        _box.Offload();
        KilledWhileCopying("2026-06-13", "IMG_9743.JPG", size: 454_813);

        var (exitCode, output) = _box.Offload();
        var (_, laterOutput) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.StartsWith(
            string.Join(Environment.NewLine,
                "Removed 1 unfinished copy that a run cut short had left in the archive (455 KB):",
                $"  {Path.Combine("2026-06-13", "IMG_9743.JPG.partial")}",
                "",
                "Card     "),
            output);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "  2026-06-14   1 file   1 already in the archive",
                "",
                "1 file that a run cut short was copying is still not in the archive:",
                $"  {Path.Combine("2026-06-13", "IMG_9743.JPG")}",
                "If the card that run was copying has not been run again since, run it again.",
                "",
                "SAFE TO FORMAT. The 1 file is in the archive, read back from there and matched against the card.",
                ""),
            output);
        Assert.Equal(new[] { "2026-06-14/IMG_0001.JPG" }, _box.ArchiveListing());
        Assert.DoesNotContain("cut short", laterOutput);
    }

    [Fact]
    public void A_picture_that_arrives_in_the_run_that_removes_its_unfinished_copy_is_not_called_missing()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday);
        _box.Offload();
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday);
        KilledWhileCopying("2026-06-14", "IMG_0002.JPG");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.StartsWith(
            string.Join(Environment.NewLine,
                "Removed 1 unfinished copy that a run cut short had left in the archive (3 KB):",
                $"  {Path.Combine("2026-06-14", "IMG_0002.JPG.partial")}",
                "",
                "Card     "),
            output);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "  2026-06-14   2 files   1 copied, 1 already in the archive",
                "",
                "SAFE TO FORMAT. All 2 files are in the archive, read back from there and matched against the card.",
                ""),
            output);
        Assert.Equal(new[] { "2026-06-14/IMG_0001.JPG", "2026-06-14/IMG_0002.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void A_run_that_never_gets_to_copying_still_says_which_pictures_are_missing()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday);
        _box.Offload();
        KilledWhileCopying("2026-06-13", "IMG_9743.JPG");

        var (exitCode, output) = _box.Offload("--day-starts", "05:00");

        Assert.Equal(2, exitCode);
        Assert.StartsWith("Removed 1 unfinished copy that a run cut short had left in the archive (3 KB):", output);
        Assert.Contains("Stopped before copying anything. Shooting days in this archive start at 00:00, not 05:00.", output);
        Assert.EndsWith(
            string.Join(Environment.NewLine,
                "",
                "1 file that a run cut short was copying is still not in the archive:",
                $"  {Path.Combine("2026-06-13", "IMG_9743.JPG")}",
                "If the card that run was copying has not been run again since, run it again.",
                ""),
            output);
    }

    [Fact]
    public void An_unfinished_copy_whose_picture_has_since_arrived_is_removed_without_asking_for_its_card()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday);
        _box.OnCard("DCIM/IMG_0002.JPG", Sunday);
        _box.Offload();
        KilledWhileCopying("2026-06-14", "IMG_0001.JPG");
        KilledWhileCopying("2026-06-14", "IMG_0002.JPG");

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.StartsWith(
            string.Join(Environment.NewLine,
                "Removed 2 unfinished copies that a run cut short had left in the archive (6 KB):",
                $"  {Path.Combine("2026-06-14", "IMG_0001.JPG.partial")}",
                $"  {Path.Combine("2026-06-14", "IMG_0002.JPG.partial")}",
                "",
                "Card     "),
            output);
        Assert.Equal(new[] { "2026-06-14/IMG_0001.JPG", "2026-06-14/IMG_0002.JPG" }, _box.ArchiveListing());
    }

    [Fact]
    public void The_archive_knows_whether_the_run_before_came_to_an_end()
    {
        bool LastRunWasCutShort()
        {
            using var turn = ArchiveTurn.Take(_box.Archive, () => { })!;
            return turn.LastRunWasCutShort;
        }

        Assert.True(LastRunWasCutShort(), "Nothing is known about an archive that has not been used yet.");
        Assert.False(LastRunWasCutShort());

        using (var killed = ArchiveTurn.Take(_box.Archive, () => { })!)
            killed.LeaveUnfinished();
        Assert.True(LastRunWasCutShort());
        Assert.False(LastRunWasCutShort());

        File.Delete(_box.InArchive(ArchiveTurn.FileName));
        Assert.True(LastRunWasCutShort());
    }

    [SkippableOnWindowsOrAsRootFact]
    public void An_unfinished_copy_that_cannot_be_removed_is_named_and_tried_again_by_the_run_after()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Sunday);
        _box.Offload();
        KilledWhileCopying("2026-06-13", "IMG_9743.JPG");
        Sandbox.Freeze(_box.InArchive("2026-06-13"));

        var (exitCode, output) = _box.Offload();
        Sandbox.Freeze(_box.InArchive("2026-06-13"), frozen: false);
        var (_, laterOutput) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.StartsWith(
            "1 unfinished copy that a run cut short had left in the archive could not be removed and is still there:" +
            Environment.NewLine + $"  {Path.Combine("2026-06-13", "IMG_9743.JPG.partial")}: ",
            output);
        Assert.StartsWith("Removed 1 unfinished copy that a run cut short had left in the archive (3 KB):", laterOutput);
        Assert.Equal(new[] { "2026-06-14/IMG_0001.JPG" }, _box.ArchiveListing());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_card_pulled_out_part_way_stops_the_copy_and_says_how_far_it_got(bool leavingItsFolder)
    {
        for (var n = 1; n <= 6; n++)
            _box.OnCard($"DCIM/IMG_000{n}.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive)
        {
            BeforeReadBack = partial =>
            {
                if (partial.Contains("IMG_0002"))
                    _box.PullCard(leavingItsFolder);
            },
        };

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "  2026-06-13   2 files   2 copied",
                "",
                "Stopped: the card is gone. DO NOT FORMAT THIS CARD.",
                $"{_box.Card} could no longer be read when the copy reached {Path.Combine("DCIM", "IMG_0003.CR3")}. " +
                "The card or its reader has probably come unplugged.",
                "The copy got through 2 of the card's 6 files: they are in the archive and verified. The other 4 are still to do.",
                "Put the card back in and run the same command again to carry on; files already in the archive are not copied twice.",
                ""),
            output.ToString());
        Assert.Equal(new[] { "2026-06-13/IMG_0001.CR3", "2026-06-13/IMG_0002.CR3" }, _box.ArchiveListing());

        _box.PutCardBack();
        var (exitCode, secondOutput) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.Contains("6 files   4 copied, 2 already in the archive", secondOutput);
        Assert.Contains("SAFE TO FORMAT. All 6 files are in the archive", secondOutput);
    }

    [Fact]
    public void A_card_pulled_out_before_the_first_file_is_done_is_reported_the_same_way()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive);
        _box.PullCard();

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Empty(results);
        Assert.StartsWith("Stopped: the card is gone. DO NOT FORMAT THIS CARD.", output.ToString());
        Assert.Contains($"when the copy reached {Path.Combine("DCIM", "IMG_0001.CR3")}.", output.ToString());
        Assert.Contains("The copy had not got through any of the card's files yet: all 2 are still to do.", output.ToString());
        Assert.DoesNotContain("IMG_0002", output.ToString());
        Assert.Empty(_box.ArchiveListing());
    }

    [Fact]
    public void What_went_wrong_before_the_card_was_pulled_out_is_still_named()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0003.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0003.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0004.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive)
        {
            BeforeReadBack = partial =>
            {
                if (partial.Contains("IMG_0001"))
                    File.AppendAllText(partial, "damage");
                if (partial.Contains("IMG_0003.CR3"))
                    _box.PullCard();
            },
        };

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(new[] { Outcome.Failed, Outcome.Copied, Outcome.Copied }, results.Select(r => r.Outcome));
        Assert.Contains("  2026-06-13   3 files   2 copied, 1 FAILED", output.ToString());
        Assert.Contains($"when the copy reached {Path.Combine("DCIM", "IMG_0003.JPG")}.", output.ToString());
        Assert.Contains(
            "The copy got through 2 of the card's 5 files: they are in the archive and verified. The other 3 are still to do." +
            Environment.NewLine +
            "Before the card went, 1 item could not be copied:" + Environment.NewLine +
            $"  {Path.Combine("DCIM", "IMG_0001.CR3")}: the copy in the archive did not match the card when read back" +
            Environment.NewLine +
            "Put the card back in",
            output.ToString());
        Assert.DoesNotContain("IMG_0004", output.ToString());
        Assert.Equal(new[] { "2026-06-13/IMG_0002.CR3", "2026-06-13/IMG_0003.CR3" }, _box.ArchiveListing());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_archive_that_goes_away_part_way_stops_the_copy_and_is_not_made_again(bool leavingItsFolder)
    {
        for (var n = 1; n <= 6; n++)
            _box.OnCard($"DCIM/IMG_000{n}.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive)
        {
            BeforeReadBack = partial =>
            {
                if (partial.Contains("IMG_0002"))
                    _box.DropArchive(leavingItsFolder);
            },
        };

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "  2026-06-13   1 file   1 copied",
                "",
                "Stopped: the archive is gone. DO NOT FORMAT THIS CARD.",
                $"The archive was no longer at {_box.Archive} when the copy reached {Path.Combine("DCIM", "IMG_0002.CR3")}. " +
                "Check that its drive is still connected.",
                "The copy got through 1 of the card's 6 files: it was in the archive and verified before it went. " +
                "The other 5 are still to do.",
                "Bring the archive back and run the same command again to carry on; files already in the archive are not copied twice.",
                ""),
            output.ToString());
        if (leavingItsFolder)
            Assert.Empty(Directory.GetFileSystemEntries(_box.Archive));
        else
            Assert.False(Directory.Exists(_box.Archive));

        Assert.True(archiver.MayHaveLeftUnfinishedCopy);
        Assert.Contains("2026-06-13/IMG_0002.CR3.partial", _box.ArchiveListing(inPulledArchive: true));

        _box.BringArchiveBack();
        var (exitCode, secondOutput) = _box.Offload("--day-starts", "00:00");

        Assert.Equal(0, exitCode);
        Assert.StartsWith("Removed 1 unfinished copy that a run cut short had left in the archive", secondOutput);
        Assert.Contains("6 files   5 copied, 1 already in the archive", secondOutput);
        Assert.Contains("SAFE TO FORMAT. All 6 files are in the archive", secondOutput);
        Assert.Equal(6, _box.ArchiveListing().Length);
    }

    [Fact]
    public void An_archive_that_goes_away_before_the_first_file_is_not_made_again_either()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var archiver = new Archiver(_box.Archive);
        _box.DropArchive();

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Empty(results);
        Assert.StartsWith("Stopped: the archive is gone. DO NOT FORMAT THIS CARD.", output.ToString());
        Assert.Contains("The copy had not got through any of the card's files yet: all 2 are still to do.", output.ToString());
        Assert.False(Directory.Exists(_box.Archive));
    }

    [Fact]
    public void An_archive_that_goes_away_while_it_is_being_checked_is_not_reported_as_missing_pictures()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0002.CR3", Saturday);
        _box.OnCard("DCIM/IMG_0003.CR3", Saturday);
        _box.Offload();
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var dropped = false;
        var archiver = new Archiver(_box.Archive, progress: (_, bytesDone) =>
        {
            // The first picture has been compared by now; the second is about to be.
            if (dropped || bytesDone == 0)
                return;
            dropped = true;
            _box.DropArchive();
        });

        var results = archiver.Archive(card);
        var output = new StringWriter();
        var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped);

        Assert.False(safe);
        Assert.Equal(new[] { Outcome.AlreadyArchived }, results.Select(r => r.Outcome));
        Assert.Contains("Stopped: the archive is gone. DO NOT FORMAT THIS CARD.", output.ToString());
        Assert.Contains("The copy got through 1 of the card's 3 files: it was in the archive and verified before it went.", output.ToString());
        Assert.DoesNotContain("CHECK YOUR ARCHIVE", output.ToString());
        Assert.False(Directory.Exists(_box.Archive));
    }

    [SkippableOnWindowsFact]
    public void A_picture_finished_just_as_the_card_is_pulled_out_keeps_the_date_it_had_on_the_card()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0002.JPG", Saturday);
        var card = CardScanner.Scan(_box.Card, TimeSpan.Zero);
        var pulled = false;
        var archiver = new Archiver(_box.Archive, progress: (_, bytesDone) =>
        {
            // The first picture has been read in full by now, but the copy is not finished with it.
            if (pulled || bytesDone == 0)
                return;
            pulled = true;
            _box.PullCard();
        });

        var results = archiver.Archive(card);

        Assert.Equal(new[] { Outcome.Copied }, results.Select(r => r.Outcome));
        Assert.Equal(StopReason.CardGone, archiver.Stopped?.Reason);
        Assert.Equal(Saturday, File.GetLastWriteTime(_box.InArchive("2026-06-13", "IMG_0001.JPG")));
    }

    [Fact]
    public void A_picture_left_with_an_impossible_date_gets_the_cards_date_when_the_card_is_run_again()
    {
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.OnCard("DCIM/IMG_0002.JPG", Saturday);
        _box.Offload();
        File.SetLastWriteTimeUtc(_box.InArchive("2026-06-13", "IMG_0002.JPG"), new DateTime(1901, 12, 13, 20, 45, 52, DateTimeKind.Utc));

        var (exitCode, output) = _box.Offload();
        var (_, laterOutput) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(Saturday, File.GetLastWriteTime(_box.InArchive("2026-06-13", "IMG_0002.JPG")));
        Assert.Contains(
            "Gave 1 file in the archive the date it has on the card. It was dated before 1980, " +
            "which is what a copy cut short by a pulled card could leave behind:" + Environment.NewLine +
            $"  {Path.Combine("2026-06-13", "IMG_0002.JPG")}" + Environment.NewLine,
            output);
        Assert.Contains("SAFE TO FORMAT. All 2 files are in the archive", output);
        Assert.DoesNotContain("the date it has on the card", laterOutput);
    }

    [Fact]
    public void A_picture_given_another_date_in_the_archive_keeps_it()
    {
        var afterTheWedding = new DateTime(2026, 7, 1, 9, 0, 0);
        _box.OnCard("DCIM/IMG_0001.JPG", Saturday);
        _box.Offload();
        File.SetLastWriteTime(_box.InArchive("2026-06-13", "IMG_0001.JPG"), afterTheWedding);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(0, exitCode);
        Assert.Equal(afterTheWedding, File.GetLastWriteTime(_box.InArchive("2026-06-13", "IMG_0001.JPG")));
        Assert.DoesNotContain("the date it has on the card", output);
    }

    [Fact]
    public void Refuses_to_start_when_the_archive_folder_is_missing()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var missing = Path.Combine(_box.Archive, "not-plugged-in");
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Card, missing }, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("The archive folder does not exist", output.ToString());
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void Refuses_an_archive_inside_the_card()
    {
        _box.OnCard("DCIM/IMG_0001.CR3", Saturday);
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Card, Path.Combine(_box.Card, "DCIM") }, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("separate folders", output.ToString());
    }

    [Fact]
    public void Folders_given_the_wrong_way_round_are_refused_before_the_card_is_touched()
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        _box.Offload();
        _box.OnCard("DCIM/100CANON/IMG_0002.CR3", Sunday);
        var cardBefore = _box.CardListing();
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Archive, _box.Card, "--day-starts", "04:00" }, output);

        Assert.Equal(2, exitCode);
        Assert.Equal(
            "Stopped before copying anything. The folder to copy into is a camera card (it has a DCIM folder):\n" +
            $"  {_box.Card}\n" +
            "offload only reads from cards and never writes onto one. The card goes first and the archive second:\n" +
            $"  offload {_box.Card} {_box.Archive} --day-starts 04:00" + Environment.NewLine,
            output.ToString());
        Assert.Equal(cardBefore, _box.CardListing());
    }

    [Theory]
    [InlineData("DCIM")]
    [InlineData("dcim")]
    public void Copying_from_one_card_onto_another_is_refused(string dcimOnSecondCard)
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        Directory.CreateDirectory(_box.InArchive(dcimOnSecondCard));
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Card, _box.Archive }, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("is a camera card (it has a DCIM folder)", output.ToString());
        Assert.EndsWith("never writes onto one." + Environment.NewLine, output.ToString());
        Assert.Empty(_box.ArchiveListing());
        Assert.Equal(new[] { dcimOnSecondCard }, Directory.GetDirectories(_box.Archive).Select(Path.GetFileName));
    }

    [Fact]
    public void A_folder_inside_a_cards_DCIM_folder_is_refused_as_the_archive()
    {
        _box.OnCard("DCIM/100CANON/IMG_0001.CR3", Saturday);
        var insideSecondCard = _box.InArchive("DCIM", "100CANON");
        Directory.CreateDirectory(insideSecondCard);
        var output = new StringWriter();

        var exitCode = Program.Run(new[] { _box.Card, insideSecondCard }, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("is a camera card (it is inside a DCIM folder)", output.ToString());
        Assert.Empty(Directory.GetFileSystemEntries(insideSecondCard));
    }

    [Fact]
    public void A_card_without_pictures_is_not_called_safe()
    {
        _box.OnCard("MISC/AUTPRINT.MRK", Saturday);

        var (exitCode, output) = _box.Offload();

        Assert.Equal(2, exitCode);
        Assert.Contains("No photos or videos were found", output);
        Assert.DoesNotContain("SAFE TO FORMAT", output);
    }

    [Theory]
    [InlineData]
    [InlineData("only-one-folder")]
    [InlineData("a", "b", "--day-starts", "teatime")]
    [InlineData("a", "b", "--clock")]
    [InlineData("a", "b", "--fast")]
    public void Explains_itself_when_the_command_is_wrong(params string[] args)
    {
        var output = new StringWriter();

        var exitCode = Program.Run(args, output);

        Assert.Equal(2, exitCode);
        Assert.Contains("offload --help", output.ToString());
    }
}

/// <summary>Windows does not let a card's folder be taken away while a file on it is open, which is how a pulled card is played here.</summary>
internal sealed class SkippableOnWindowsFactAttribute : FactAttribute
{
    public SkippableOnWindowsFactAttribute()
    {
        if (OperatingSystem.IsWindows())
            Skip = "Needs a system where a folder can be moved away while a file in it is open.";
    }
}

/// <summary>File permissions are how these tests make something unreadable; that needs Unix and a normal user.</summary>
internal sealed class SkippableOnWindowsOrAsRootFactAttribute : FactAttribute
{
    public SkippableOnWindowsOrAsRootFactAttribute()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            Skip = "Needs Unix file permissions and a user who is bound by them.";
    }
}
