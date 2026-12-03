# Lyricod

## English | [简体中文](README.zh-CN.md)

Lyricod brings synced lyrics to Windows with a floating Liquid Glass lyric island, featuring real-time background refraction, word-by-word highlighting, and fluid animations. Lyrics can also be displayed directly on the desktop or in a dedicated lyrics window.

Works with Spotify, QQ Music, NetEase Cloud Music, Apple Music, and other players supported by Windows media controls. Make it your own with translations, pronunciation, album-inspired colours, and customizable appearance.

[Download Lyricod](https://github.com/Indarkdust/Lyricod-App/releases)

![Lyricod Glass island with the Lifelike effect, floating over a detailed wallpaper that shows through its edges](assets/island-glass.en.gif)

## Ways to view lyrics

### Lyricod Island

The island floats at the top of the screen by default and highlights lyrics word by word as the song plays. It adjusts its width to the current line and can show translations, pronunciation, or the next line under it. Its accent colour can follow the album artwork or be one you choose, and can be applied to the entire island (off by default).

![Lyricod Island highlighting lyrics as music plays](assets/island.gif)

<details>
<summary>The accent colour applied to the entire island</summary>

![The island's mini player twice: above with white text, below with the song title, artist, times and translation in the album's colour](assets/island-accent.png)

</details>

Hovering over the island can expand it into a mini player or hide it temporarily so you can use what's behind it. You can also combine both actions: the island hides when the pointer moves onto it. To expand the mini player, move across the island horizontally, then down (or up, for a floating island at the bottom of the screen). The island can fade out after playback pauses. In the mini player, resting the pointer on the progress bar shows the time at that point, for players that can be seeked.

![Expanding the lyric island into a mini player](assets/island-gesture.gif)

<details>
<summary>How to expand the mini player with the mouse</summary>

![Move sideways across the island, then move down](assets/island-gesture-guide.png)

</details>

The floating island can be moved anywhere on the screen. How you move it depends on what it does when the pointer enters. If it can expand (as it can by default, with the gesture above), hold the open mini player for a moment, then drag. If it's kept as is, rest the pointer on it, then drag the handle that appears. If it only hides, press **Move** under Settings > Lyricod Island > Floating options, then drag it. As you drag it past the middle of the screen, it snaps to the centre. Near screen edges, it expands inward to keep the lyrics and mini player on screen. To keep it attached to the top edge of the screen instead, set Island mode to **Top of screen** in Settings > Lyricod Island; switch back to Floating to move it again.

![Holding the island's open mini player, dragging it across the screen and letting it snap to the centre](assets/island-move.gif)

![The floating island in the middle of the screen, near the top-left corner and near the bottom-right corner, each with a different song: the island hides as the pointer sweeps sideways across it, and moving down (or up near the bottom of the screen) opens the mini player towards the inside of the screen](assets/island-floating.en.gif)

Lyricod Glass gives the island a transparent background. New installs on Windows 11 start with it, and you can switch between Lyricod Glass and the Classic island in Settings > Lyricod Island > Theme. The default Liquid effect adds a slight blur, edge refraction and highlights. New installs use its **Lifelike** 3D effect, where light along the top and bottom brightens what shows through and a dark line runs down the sides. You can also choose Clear or Frosted, pick a glass tint (Neutral, Album colour or Light) and adjust transparency. Liquid has extra settings for blur, refraction and the 3D effect (Off, Bright, Soft or Lifelike), and **Album light**, where the cover's colour tints the edge light and glows across the glass from the cover.

<details>
<summary>The four 3D effects side by side</summary>

![The same glass island four times: top row Off and Bright, bottom row Soft and Lifelike](assets/glass-effects.png)

</details>

On supported Windows 11 versions, the live Liquid Glass island appears in screenshots and recordings, including NVIDIA Instant Replay. On older versions, the island may be hidden from capture to prevent visual feedback. You can temporarily show it using **Show in screenshots**.

### Desktop lyrics

Display lyrics above other windows: the current line, and under it the translation, pronunciation, both, or the next line. Clicks pass through the lyrics. To move them, rest the pointer on them, then drag the handle that appears at the end of the line.

![Desktop lyrics with word-by-word highlighting, pronunciation and translation](assets/desktop-lyrics.gif)

![Resting the pointer on desktop lyrics, then dragging them by the handle that appears at the end of the line](assets/desktop-lyrics-move.gif)

### Lyrics window

View the whole song in a separate window, with optional album artwork in the background. Lyrics scroll with playback. With synced lyrics, clicking a line seeks to that point in the song if the player allows it. If you scroll the lyrics yourself, the window returns to the current line a few seconds after you stop. The window has its own playback controls; in a wide window or full screen, they fade out while music plays and the pointer is still. Its progress bar takes the cover's colour, and shows the time at the point the pointer rests on. Space plays or pauses, and the Left and Right arrow keys go back or forward 5 seconds. Press F11 for full screen, or click the pin to keep the window above other windows. If the window is open when you quit Lyricod, it opens again the next time Lyricod starts.

![Separate lyrics window with album art and the current line half sung](assets/lyrics-window.en.png)

In Settings > Lyrics window > Sung lyrics you can change how sung words are highlighted in this window. The default is **Sweep with a lift**, where each word rises a little as it's sung; the others are a colour sweep, a glowing sweep, and the whole line at once.

![Lyrics window with Sweep with a lift: sung words rise and glow](assets/lyrics-window-lift.gif)

### Tray panel

Lyricod also runs in the system tray. Open its tray panel to control playback, show or hide the lyric views, choose lyrics, or adjust the current song's timing. When nothing is playing, the panel has a button to open the player you last listened with. You can set global shortcuts for common actions in Settings > Shortcuts.

<img src="assets/tray-panel.en.png" alt="Lyricod tray panel with playback controls, the three lyric views, and lyric settings" width="360">

## Supported players

Lyricod reads playback information through Windows media controls. If a player appears there, Lyricod can usually follow it. This includes Spotify, QQ Music, NetEase Cloud Music, Apple Music, and some browser music players.

When multiple players are open, Lyricod follows the one currently playing by default. You can also select a player in Settings > General.

To open your music player together with Lyricod, turn on **Open the music player when Lyricod starts** in Settings > General. It opens the player you last listened with when you start Lyricod yourself, not when Lyricod starts with Windows, and not if the player is already running. A web browser is never the player it opens.

Some players do not report an accurate playback position. In that case, Lyricod keeps time itself, which may cause lyrics to drift after pausing or seeking. See the NetEase Cloud Music section below for details.

For videos in browsers, Lyricod only displays lyrics when it can match the content to a song. You can disable lyric searches for browsers and other apps in Settings > Lyrics.

## Lyrics sources

Lyricod searches NetEase Cloud Music, QQ Music, [LRCLIB](https://lrclib.net) and the [AMLL TTML DB](https://github.com/amll-dev/amll-ttml-db), starting with the platform you're listening on. The AMLL TTML DB, a community collection of word-by-word lyrics with translations and romanisation, is asked last: when NetEase, QQ Music and LRCLIB have no synced lyrics with a matching title, and only when the song is clearly in the database (the same title in full and the same artist). Depending on the song and source, results may include word-by-word or line-synced lyrics, translations, and pronunciation. When one platform has a song word by word and the other only line by line, the word-by-word lyrics come with the translation from the platform you're listening on. Pronunciation can be highlighted as it's sung as well: QQ Music's romaji, and the pinyin, romaji or romanised Korean that Lyricod works out for word-by-word lyrics. Lyrics are cached on your PC for later playback.

If Lyricod finds the wrong song, open Choose Lyrics to compare search results and preview the lyrics before selecting one. Your choice and any timing adjustment are saved for that song, even if you clear the lyrics cache.

![Choose Lyrics dialog comparing search results and previewing lyrics](assets/choose-lyrics.en.png)

You can adjust timing for the current song from the tray panel or Settings > Lyrics. Settings > Lyrics also has an offset that applies to all songs.

## Download and install

Download the version for your PC from [Releases](https://github.com/Indarkdust/Lyricod-App/releases):

- **x64**: for most Windows PCs with Intel or AMD processors.
- **ARM64**: for Windows PCs with Arm processors.
- **Installer (setup.exe)**: installs for the current user without administrator access.
- **Portable (zip)**: extract the archive and run `Lyricod.exe`. Keep the `app` folder next to it.
- **Patch (patch-….zip)**: used by in-app updates. You don't need to download these.

Lyricod runs in the Windows system tray after launch. If no window appears, look for its icon in the notification area.

The app is currently unsigned, so Windows may display a warning the first time it runs. Check where you downloaded the file before deciding whether to proceed.

Lyricod checks for updates once a day. You can disable this in Settings > About. Both installed and portable versions support in-app updates. An update downloads only the changed files when it can, and the full version otherwise. You can also download a new version manually.

Settings, cached lyrics, downloaded fonts and an error log are stored in `%LOCALAPPDATA%\Lyricod` and are kept during updates. Uninstalling the app does not remove this folder; delete it manually if you want to remove the data as well.

When you report a problem, please include `lyricod.log` from that folder and the details shown in Settings > About > Diagnostics. The log can contain file paths with your Windows user name, so check it before sharing.

## NetEase Cloud Music lyrics out of sync?

NetEase Cloud Music generally reports which song is playing but does not provide Windows with its playback position. Lyricod therefore tracks time itself, so lyrics may drift after you pause or seek.

For more accurate synchronization, you can use **InfLink-rs**, a third-party plugin that runs through **BetterNCM**. Both are maintained by other developers and change how NetEase Cloud Music runs. Install them only if you are comfortable with that.

The easiest way is through Lyricod: open Settings > General > NetEase Cloud Music sync. Lyricod downloads [a small helper](https://github.com/darkdust-c/Lyricod-CM-Helper) to install BetterNCM and InfLink-rs, and verifies the downloaded files before installation. NetEase Cloud Music restarts during setup, and Windows asks for administrator permission, because NetEase Cloud Music is installed in Program Files.

This setting appears when NetEase Cloud Music is installed, and supports 64-bit NetEase Cloud Music 3.x. If you'd rather install them manually:

1. Quit NetEase Cloud Music. Download and run `betterncm_installer.exe` from [BetterNCM Installer releases](https://github.com/std-microblock/BetterNCM-Installer/releases/latest).
2. Open NetEase Cloud Music and install **InfLink-rs** from the BetterNCM plugin store. Alternatively, download `InfLink-rs.plugin` from [InfLink-rs releases](https://github.com/apoint123/inflink-rs/releases/latest) and copy it to `C:\betterncm\plugins`.
3. Restart NetEase Cloud Music. InfLink-rs enables **SMTC** by default. If Lyricod still can't detect playback progress, check the InfLink-rs settings.

Lyricod will detect the additional playback information automatically. You can check this in Settings > About > Diagnostics.

InfLink-rs has been tested with NetEase Cloud Music 3.1.20 through 3.1.43 and 2.10.13. If a player update causes problems, check for an updated plugin. BetterNCM can be removed by deleting `msimg32.dll` from the NetEase Cloud Music installation folder, or use Remove in Lyricod's Settings > General > NetEase Cloud Music sync if you installed it through Lyricod. Do not install the older InfLink alongside InfLink-rs.

## Customization

You can customize lyric fonts, sizes, colours, backgrounds, translations, pronunciation, island mode, theme and size, animations, hover behaviour, and global shortcuts. The island, desktop lyrics and lyrics window have separate display settings.

Lyrics use Microsoft YaHei by default. In Settings > General > Font you can choose another installed font, or download **MiSans** by Xiaomi or **LXGW WenKai Lite** (霞鹜文楷). Neither downloadable font is bundled with Lyricod: MiSans is subject to Xiaomi's licence, and LXGW WenKai Lite is an open font under the SIL Open Font License. Lyrics use a newly chosen font immediately; the rest of Lyricod's text uses it after a restart.

## Privacy

To find lyrics, Lyricod sends the song title and artist to NetEase Cloud Music and QQ Music, and the title, artist, album and duration to LRCLIB. For the AMLL TTML DB, it downloads the database's list of songs from GitHub (or jsDelivr or a mirror, gbclstudio.cn) every few hours and looks songs up on your PC; only the lyrics of a song it finds there are downloaded, so those hosts can tell which song that is. If lyric lookups for browsers and other apps are enabled, the title and artist or channel of content playing there may also be used in searches. You can turn this off in Settings > Lyrics. No additional information about your browsing or viewing is sent.

The island's audio bars use Windows audio APIs to read audio information from the current player. Lyricod does not record, save, or upload audio. You can disable music-reactive bars in Settings > Lyricod Island.

Lyricod Glass's Liquid effect reads the part of the screen behind the island to draw the glass. The image stays on your PC and is not saved or uploaded. To turn this off, choose the Clear or Frosted effect, or the Classic island, in Settings > Lyricod Island.

NetEase Cloud Music sync downloads Lyricod CM Helper from GitHub only when you choose to set it up; the helper then downloads BetterNCM and InfLink-rs from their own releases.

Fonts are downloaded only when you choose to download one: MiSans from Xiaomi's servers, and LXGW WenKai Lite from GitHub.

Automatic update checks contact GitHub once a day and can be disabled in Settings > About. An update is downloaded from GitHub only when you choose to install it.

Lyricod's error log stays on your PC and is not uploaded.

## Requirements

- Windows 10 version 1809 or newer, x64 or ARM64.
- Music-reactive audio bars require Windows 11. On Windows 10, they use a preset animation.
- Lyricod Glass's Liquid effect requires Windows 11. On Windows 10, the island starts with the Classic theme; if you choose Lyricod Glass there, Clear is used in place of Liquid.

## Credits

Inspired by [Lyricify](https://github.com/WXRIW/Lyricify-App). Lyricod Island takes inspiration from WXRIW's Dynamic Lyrics Island design (CC BY-SA 4.0). QQ Music word-by-word lyric decryption code was ported from [Lyricify Lyrics Helper](https://github.com/WXRIW/Lyricify-Lyrics-Helper) (Apache License 2.0). Pinyin support uses [ToolGood.Words](https://github.com/toolgood/ToolGood.Words) (Apache License 2.0), and tray and window helpers use [WinUIEx](https://github.com/dotMorten/WinUIEx) (MIT). Lyricod Glass's liquid effect is drawn with [Win2D](https://github.com/microsoft/Win2D) by Microsoft.

Screenshots and demo GIFs may contain song lyrics, album artwork, and other third-party content for demonstration purposes. All such content belongs to its respective rights holders and is not covered by Lyricod's Apache License 2.0.

Lyrics belong to their respective copyright holders. Lyricod is not affiliated with Microsoft, NetEase, or Tencent.

## License

Lyricod is licensed under the [Apache License 2.0](LICENSE). Third-party code, assets, and licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
