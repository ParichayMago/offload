# offload

Copies a camera card into a photo archive, one folder per shooting day, then reads every copy back
and says plainly whether the card is safe to format.

```
$ offload /media/dee/EOS_DIGITAL ~/Photos
Card     /media/dee/EOS_DIGITAL
Archive  /home/dee/Photos

Found 1,412 files to archive (118.4 GB) from 2 shooting days, taken with Canon EOS R6.

  2026-06-13   1,203 files   1,203 copied
  2026-06-14     209 files   209 copied

SAFE TO FORMAT. All 1,412 files are in the archive, read back from there and matched against the card.
```

If anything went wrong the last lines read `DO NOT FORMAT THIS CARD`, followed by each file that is
not safely in the archive and why.

The `Found` line names the camera model recorded in the card's pictures, since two Canon cards are
both called `EOS_DIGITAL`. A card with pictures from several cameras names each, the one with the
most pictures first, and a card whose files do not name a camera gets no such ending. For a clip,
the model comes from the XML file a Sony writes beside it (`C0001M01.XML`).

## Using it

```
offload <card> <archive> [--day-starts HH:MM] [--clock +H:MM]
```

- `<card>` is the card as it appears on your computer (or any folder to copy from).
- `<archive>` is your archive folder. It must already exist, so that a drive that is not plugged in
  is noticed instead of the pictures quietly going somewhere else.
- The order matters, and a mix-up is caught: if the folder to copy into is a camera card (it has a
  `DCIM` folder, or is inside one), offload stops before creating anything there.
- `--day-starts 04:00` makes a shooting day run from 04:00 to 04:00, so pictures taken after
  midnight at a reception stay in the wedding day's folder. Give it the first time you copy into an
  archive. The archive remembers it in `offload-settings.txt`, and every later run uses that time
  without being told. A new archive first used without the option changes days at midnight.
- `--clock +1:00` is for a card whose camera had its clock set wrong: it says how far off the clock
  was, and the card's pictures are filed by the real time. See "A camera whose clock was wrong".

Run it once per card, into the same archive. Running it again on a card you have already copied is
safe and useful: nothing is copied twice, and every file is compared with the archive again. The
same goes after an interruption (Ctrl+C, a pulled cable): run the same command and it carries on.

A run stopped with Ctrl+C says how far it got before it ends:

```
  2026-06-13   240 files   240 copied

Stopped before finishing. DO NOT FORMAT THIS CARD.
The copy got through 240 of the card's 700 files: they are in the archive and verified. The other 460 are still to do.
Run the same command again to carry on; files already in the archive are not copied twice.
```

The card is only ever read. No picture in the archive is ever overwritten or deleted.

## Two cards at once

Only one run copies into an archive at a time. With two card readers you can start a run for each
card straight away; the second says so and waits, then starts by itself when the first has finished:

```
Another offload run is copying into this archive. This one starts as soon as that one has finished.
```

The runs take turns through `offload.lock` at the top of the archive, which a run holds open while it
works. A run that crashes or is killed lets go of it, so it never keeps the next run out. The file
stays in the archive between runs, notes whether the last run came to an end, and can be deleted
whenever no run is going. Taking turns relies on the file locking of the drive the archive is on,
which some network drives do not provide.

## An empty picture on the card

A photo, clip or sound file of 0 bytes is a picture the camera did not finish writing, or a sign of
a damaged card. There is nothing in it to copy, so it is not put in the archive, and the run does
not end `SAFE TO FORMAT`, even though everything else on the card is in the archive:

```
  2026-09-05   35 files   35 copied

EMPTY ON THE CARD. 1 file has nothing in it (0 bytes), so there was nothing of it to copy:
  DCIM/100EOS5D/IMG_0113.CR2
The camera did not finish writing a file like this, or the card is damaged. Recovery software can sometimes get it back, but only from a card that has not been formatted or written to since.

DO NOT FORMAT THIS CARD YET. The empty file listed above can only be recovered from the card as it is now.
All 35 other files are in the archive, read back from there and matched against the card.
```

The card says this on every run, with exit code 1. Once you have recovered the picture or given it
up, the second line of the verdict is what tells you the rest is safe. Empty sidecars and the
camera's own index files are not pictures and are treated like any other.

## When the card or the archive disappears part-way

A failing file does not normally stop the run: the rest of the card is still copied. A card that is
pulled out, or whose reader comes unplugged, is different, because nothing after that point can be
read. The copy stops at the first file it cannot get and says how far it got:

```
  2026-06-13   240 files   240 copied

Stopped: the card is gone. DO NOT FORMAT THIS CARD.
/media/dee/EOS_DIGITAL could no longer be read when the copy reached DCIM/100CANON/IMG_0241.CR3. The card or its reader has probably come unplugged.
The copy got through 240 of the card's 700 files: they are in the archive and verified. The other 460 are still to do.
Put the card back in and run the same command again to carry on; files already in the archive are not copied twice.
```

The card counts as gone when the folders its pictures were found in are no longer there. Anything
that failed while the card was still in place is listed as well.

Early versions could leave the last picture finished before the card went dated 13 December 1901.
Running that card again puts it right: a picture in the archive that matches the card's but is dated
before 1980, earlier than any card can record, is given the card's date, and the report names it. A
picture carrying any later date keeps it, in case you set it on purpose.

The same goes for the archive. If its drive drops out during the copy, the run stops with
`Stopped: the archive is gone`, says how many files it had got through, and waits for you to bring
the archive back and run the command again. The archive folder is never created again under its old
name, for the same reason a missing archive is refused at the start. The archive counts as gone
when its folder is missing, or when nothing that was at its top is there any more.

## The start of the day belongs to the archive

A card copied with one start of day and run again with another would land in two day folders, so
the time is settled once per archive and kept in `offload-settings.txt` at its top:

```
day-starts 04:00
```

- A run that asks for a different time than the archive's own stops before copying anything.
- To change the time for good, edit that file. Pictures already archived stay where they are.
  Running an old card again afterwards finds its after-midnight pictures under the day they were
  filed, as described under "A camera whose clock was wrong", and does not copy them again.
- An archive that already has day folders but no settings file (one filled by an early version of
  offload) asks for `--day-starts` once, and remembers it from then on.

## A camera whose clock was wrong

When one body's clock was off, its pictures from around the change of day land in a different day
folder than the other body's pictures of the same moments. `--clock` says what to add to that
camera's times to get the real time, and the day is worked out from the result:

```
offload /media/dee/EOS_DIGITAL ~/Photos --clock +1:00    the clock was an hour slow
offload /media/dee/EOS_DIGITAL ~/Photos --clock -0:20    the clock was twenty minutes fast
```

- The `+` or `-` is required, so that the direction is always stated.
- It applies to this run's card only and is not remembered: give it on every run of that card, and
  leave it off for the other cards.
- It applies to the capture time inside a picture and to the file dates used for video and sound,
  since the same clock set both.
- Only the choice of day folder changes. The pictures, the times recorded inside them and their file
  dates are copied as they are on the card.

If the card was already run without the correction, the pictures that now belong to another day are
copied into that day's folder and proven there. The earlier copies stay where they are, because
offload never deletes or moves anything in the archive, and each is named until you have deleted it:

```
Filed by the corrected clock, but also still in the folder of the day the camera's own clock gave (4 files):
  2026-09-05/IMG_0117-2.CR2 is a second copy of 2026-09-06/IMG_0117.CR2
  2026-09-05/IMG_0117-2.JPG is a second copy of 2026-09-06/IMG_0117.JPG
  2026-09-05/IMG_0118-2.CR2 is a second copy of 2026-09-06/IMG_0118.CR2
  2026-09-05/IMG_0118-2.JPG is a second copy of 2026-09-06/IMG_0118.JPG
An earlier run without this --clock put them there. offload never deletes from the archive; delete the second copies yourself.
```

A second copy is found when it is directly in that day's folder under the picture's name, with or
without a `-2`, and has the same contents.

A run of that card without `--clock` does not copy those pictures again under the camera's own day.
Before copying a shot that is not in its day's folder, offload looks in the folders of the day
before and the day after, again for the picture's name and the same contents. A shot found there
is checked there, anything missing from it is put back there, and the report says so:

```
Found in the folder of a neighbouring day, where an earlier run filed them, and left there (4 files):
  2026-09-06/IMG_0117.CR2, not 2026-09-05
  2026-09-06/IMG_0117.JPG, not 2026-09-05
  2026-09-06/IMG_0118.CR2, not 2026-09-05
  2026-09-06/IMG_0118.JPG, not 2026-09-05
By the camera's own clock they belong under the other day. If that run was given --clock, give it on every run of this card.
```

If the pictures are under both days, a run without `--clock` cannot tell which day is right, so it
names both copies and leaves the choice to you:

```
In the archive twice, under two days (2 files):
  2026-09-05/IMG_0117-2.CR2 and 2026-09-06/IMG_0117.CR2 are the same file
  2026-09-05/IMG_0117-2.JPG and 2026-09-06/IMG_0117.JPG are the same file
Runs of this card with and without --clock file pictures taken near the change of day under different days. offload never deletes from the archive; delete the copies under the wrong day yourself.
```

## When the archive is not as it was left

Running the command again with the card still in hand also checks the archive. A file that has
changed or gone missing since it was copied is named just above the verdict:

```
CHECK YOUR ARCHIVE. 2 files in it are not as they should be:
  2026-06-12/IMG_9970.JPG was missing from the archive. It has been copied from this card again.
  2026-06-13/IMG_9982.JPG has changed since it was copied from this card. Unless you edited it yourself, it has gone bad. A good copy from the card is beside it as IMG_9982-2.JPG.
```

- A missing file is put back from the card under its old name. That includes pictures you deleted
  from the archive on purpose, if you run their card again.
- A changed file is left alone, because offload cannot tell damage from an edit you made on purpose.
  The card's file is stored beside it. To tidy up, delete the bad file and give the `-2` copy the
  original name.
- Either way the card's file ends up in the archive and is proven like any other, so the verdict on
  the card can still be `SAFE TO FORMAT`.

This works from the checksum recorded when each file was copied (see below), and only for files
that share a name with something on the card being run. A file that was put in the archive before
checksums were kept cannot be noticed as missing. If such a file has changed, it is reported when it
has the same name and size as a file on the card but different contents. A file that cannot be read
at all is reported too.

## What ends up where

- Day folders are named `2026-06-13`. Files keep their names and sit directly in the day folder.
- Any folder whose name starts with the date is that day's folder, so you can rename one to
  `2026-06-13 Hartley wedding`, or make it yourself beforehand, and offload uses it.
- Pictures you put in a day folder by hand are recognised and not copied again. So are pictures in
  folders inside it, at any depth: a card's whole `100CANON` folder dragged in, or a day you sorted
  into folders after it was copied. A picture counts as the card's when it has the same name and,
  read in full, the same contents. The report says which folders hold them, so that you do not throw
  one away thinking the pictures are beside it:

  ```
  Already in the archive in a folder inside the day's folder, so not copied again (13 files):
    2026-06-13 Hartley wedding/100CANON: 13 files
  ```

  The checks for changed and missing files described above only cover the day folder itself. A
  picture in a folder inside it that no longer matches the card is simply not counted, and the
  card's file is copied into the day folder.
- If two folders start with the same date, offload stops before copying and names them, because it
  cannot tell which one the day's pictures belong in.
- The day comes from the capture time stored inside the picture. Video, sound, and pictures that do
  not carry a capture time use the file's date on the card.
- A raw file, its JPEG and its sidecars (`IMG_0001.CR3`, `IMG_0001.JPG`, `IMG_0001.XMP`) always land
  in the same folder.
- When a different picture with the same name is already in that day's folder (a second camera, or a
  counter that rolled over), the new one is stored as `IMG_0001-2.CR3`, with its JPEG and sidecars
  renamed to match. The report names every file stored this way, on the run that copies it and on
  any later run of the same card:

  ```
  Stored under a different name from the card's, because that name was already taken in the day's folder (13 files):
    IMG_0001.JPG to IMG_0013.JPG are in 2026-06-13 as IMG_0001-2.JPG to IMG_0013-2.JPG (13 files)
  ```
- The name is taken whatever kind of file has it. With one body's raw-only `IMG_0001.CR3` in the
  folder, a second body's `IMG_0001.CR2` and `IMG_0001.JPG` are stored as `IMG_0001-2.CR2` and
  `IMG_0001-2.JPG`, so that the JPEG cannot pass for the JPEG of the first body's raw file.
- A file with the same number and another extension counts as the same picture only when both say so
  themselves: the same capture time and the same camera (its model and, where the files give it, the
  serial number of the body). That is how the JPEGs of a camera that writes raw files to one card and
  JPEGs to a second end up beside their raw files. Clips, and pictures that do not carry these
  details, count as different pictures.
- `-2` marks a name that was already in use, not a camera. A second body's pictures whose numbers the
  first body did not use that day keep the names they have on the card.
- Frames of two bodies that an earlier version of offload stored under one number stay as they are:
  running either card again renames and copies nothing. To part them, rename the second body's files
  yourself (`IMG_0001.CR2` to `IMG_0001-2.CR2`, `IMG_0001.JPG` to `IMG_0001-2.JPG`). Running that
  card again then finds them under those names.
- Each day folder also holds `checksums.sha256`, the checksum of every file as it was when it was
  copied. This is what tells a file that has changed or gone missing from a different picture with
  the same name.
  It is in the format of the `sha256sum` tool, so `sha256sum -c --ignore-missing checksums.sha256`
  inside a day folder checks that folder without the card. Pictures found in folders inside the day
  folder are listed with their folder, as `100CANON/IMG_0001.JPG`.
- Index files that the camera keeps for itself are not copied, and only their number is mentioned:
  Canon's `DCIM/CANONMSC/*.CTG`, Nikon's `NIKON001.DSC`, Sony's `SONYCARD.IND` and `AVF_INFO` folder.
  The same goes for the preview frame a Sony keeps for each clip, the JPEGs in its `THMBNL` folder
  such as `PRIVATE/M4ROOT/THMBNL/C0001T01.JPG`, and for `MEDIAPRO.XML` and `STATUS.BIN` in
  `PRIVATE/M4ROOT`, which the camera writes when it formats a card.
  Clutter written by computers (`.Trashes`, `._*`, `System Volume Information`, `Thumbs.db`) is
  ignored without mention.
- Any other file that is not a photo, video or sound is not copied either, but each one is listed
  and the verdict reads `SAFE TO FORMAT, unless you want the ... listed above`, so you can see
  exactly what formatting would discard.

## How a file is proven

While a file is copied, a SHA-256 checksum of what was read from the card is calculated. The copy is
forced onto the archive drive, read back in full, and its checksum compared. Only then does the file
get its real name; until that moment it is called `<name>.partial`. On Linux the system is also told
to drop its in-memory copy first, so the read-back comes from the drive itself; on Windows and macOS
the system may answer part of the read-back from memory.

A file that was already in the archive is read in full on both sides and compared the same way.
Each proven file's checksum is added to `checksums.sha256` in its day folder.

## What a run that was cut short leaves behind

A run that is killed, or loses power or its archive drive, can leave the copy it was making in a day
folder as `<name>.partial`. The next run of any card, into that archive, removes what it finds under
such a name directly in the day folders, and says so before anything else:

```
Removed 1 unfinished copy that a run cut short had left in the archive (455 KB):
  2026-08-22/IMG_9743.JPG.partial
```

Running the same card again brings the picture in, and nothing more is said. If the picture is still
not in its folder when the run ends, as when another card was run, the report says so just above
the verdict:

```
1 file that a run cut short was copying is still not in the archive:
  2026-08-22/IMG_9743.JPG
If the card that run was copying has not been run again since, run it again.
```

Looking through every day folder takes a while on a large archive, so it is only done when the run
before did not come to an end, which `offload.lock` keeps note of, or when nothing is known about
it, as on the first run with this version.

## Exit codes

| Code | Meaning |
| --- | --- |
| 0 | Safe to format |
| 1 | Not safe: at least one file is not proven to be in the archive, a picture on the card is empty, or the card or the archive disappeared part-way |
| 2 | Did not start: wrong arguments, missing folder, the archive is a camera card, a start of day that differs from the archive's, archive drive too full, or no pictures found |
| 130 | Stopped with Ctrl+C |

## Building

Needs the .NET 8 SDK.

```
dotnet publish src/Offload -c Release
dotnet test
```

The program is then at `build/publish/Offload/release/offload`. To run it as `offload` from anywhere,
link it into a folder on your `PATH`, for example:

```
ln -s "$PWD/build/publish/Offload/release/offload" ~/.local/bin/offload
```

Everything the build produces goes into `build/` at the top of the repository (set in
`Directory.Build.props`); there are no `bin` or `obj` folders next to the sources. The tests make
their small test cards in `build/test-cards/` and remove them when they finish.
