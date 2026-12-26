# Live Stream Chapterizer

Builds a YouTube chapter list for a speed skating livestream from FinishLynx `.lif` result files.

1. The YouTube Data API v3 (`videos.list`, `part=liveStreamingDetails`) gives the stream's `actualStartTime` (UTC).
   Without an API key, or if the API call fails, the app reads `liveBroadcastDetails.startTimestamp` from the video's
   public watch page instead. That page is not an official API and YouTube may change it, so the API is tried first.
2. Each `.lif` header line gives the race number, event name and the start time of day (field 11).
3. A `.lif` file has no date, so each race's date is the day its file was last saved (FinishLynx saves it just after
   the race), in the chosen meet time zone. Races that did not start between the stream's start and end are ignored,
   with a warning, so one results folder can serve a multi-day meet with a stream per day.
   If a result is edited on a later day, its file has that later date and the race is ignored too.
   Each chapter's offset is race start minus stream start, less an optional lead-in.

**Dropouts.** When the stream drops out and reconnects, YouTube's recording leaves out the gap, so every later race
is later in real time than in the video. The app compares the recording's length with the time the stream was live
and warns when time was lost. On the **Timing corrections** tab, give the first race after each dropout and where its
gun is in the video (`H:MM:SS`, or a "Copy video URL at current time" link); that race and all later ones move by the
difference, until the next correction. The rows are kept in race order, and each race can have only one correction.
Corrections are saved per video.

The clock button in the video link field lists every video you have created chapters for, newest first, with a
filter. Picking one fills in its link, results folder, time zone and lead-in, restores its corrections and creates the
chapters. A stream that had ended when it was first looked up opens from its saved times, without asking YouTube;
**Create chapters** always looks it up again. Videos stay in the list until you remove them (× and then Remove),
which also deletes their corrections. Pasting or typing the link of a video already in the list fills in its results
folder, time zone and lead-in too. A folder is only remembered for a video if it had races during that stream, so a
run with the wrong folder doesn't replace the right one.

The chapter list is plain `H:MM:SS Title` lines: copy it from the app into the video description
(YouTube Studio → Content → the video → Details → Description). The Links tab has a link that opens the video at
each chapter (`&t=<seconds>s`), for sharing a race; the button at the end of each row copies that race's link.
Nothing is written to disk.
YouTube only shows chapters if the first one is at `0:00`, there are at least 3, and each lasts at least 10 seconds.
Titles are the race number and event name (e.g. `26A Open Women A 1500m Heat (2 + 4)`).
The app adds a `0:00 Stream start` chapter when needed and warns about the other rules.
It also shows how many of YouTube's 5,000 description characters the list uses, and warns when it is over 4,500,
over 5,000, or contains `<` or `>` (which YouTube does not allow in descriptions).

## Run

```
dotnet run --project src/LiveStreamChapterizer
```

## API key (optional)

The key can come from any Google account; it does not need access to the channel. It reads public and unlisted videos, not private ones.
Create a key in Google Cloud Console (APIs & Services → enable "YouTube Data API v3" → Credentials → API key).
Paste it into the app, or set `YOUTUBE_API_KEY` in the environment.
The form's values, including the key, are saved in plain text in `settings.json`, in
`~/Library/Application Support/LiveStreamChapterizer/` (macOS), `~/.config/LiveStreamChapterizer/` (Linux) or
`%APPDATA%\LiveStreamChapterizer\` (Windows).

## Build and release

- `./run.sh` builds and runs the app with the installed .NET SDK.
- `./test.sh` runs the tests (`tests/LiveStreamChapterizer.Tests`, xUnit). They use small made-up `.lif` files and
  canned YouTube replies, so they need no meet data or network. The **Tests** GitHub action runs them on every push,
  on Windows and Linux, and the release action runs them before it builds.
- Mutation tests (Stryker.NET) check that the tests catch changes to the core library: run `dotnet tool restore`,
  then `dotnet stryker` in `tests/LiveStreamChapterizer.Tests`. The report is in `StrykerOutput/`. The five
  mutants that survive cannot change what the code does (e.g. `<` to `<=` where the two values are never equal).
- `./build.sh [version]` makes self-contained executables (no .NET install needed) and zips them into `dist/`:
  Windows x64, macOS Apple silicon and macOS Intel.
- The **Build and Release** GitHub action (run it from the Actions tab) bumps the version from the latest `v*` tag,
  runs `build.sh`, and publishes the zips as a GitHub release.

The executables are not signed with a developer certificate. On macOS, a downloaded copy is blocked until you
remove the quarantine flag (`xattr -d com.apple.quarantine LiveStreamChapterizer`) or allow it in
System Settings → Privacy & Security. On Windows, SmartScreen may ask you to confirm with "Run anyway".
