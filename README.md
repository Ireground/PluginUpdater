# PluginUpdater

Keeps all your Ireground plugins and Windows apps up to date from one window.

## Install

Go to **Releases** → download `PluginUpdater-Setup-x.y.z.exe` → run it. No admin needed.
(If Windows says "Windows protected your PC": **More info → Run anyway**.)

## What it does

- Finds every Ireground repo on GitHub that publishes a Windows build — **new plugins show up by themselves**.
- **Plugins** section: VST3s, installed into `C:\Program Files\Common Files\VST3` (change it with **VST3 folder…**). Plugins you copied by hand are recognised too, as a folder or as a single `.vst3` file, also in sub-folders.
- **Apps** section: Cubby, BlendIn, Versecut, WhatYouHear, SharedFolder, Quick Mark and PluginUpdater itself.
- Shows *Installed* vs *Latest* for each, with **Update all** for everything that's ticked.
- **Tick box** on each row: untick to skip it (skipped items are left out of *Update all*).
- **What's new**: the latest changes; ones newer than what you have get a blue dot.
- **Roll back**: goes back to the previous version. Press it again to return.
- Warns you if **REAPER/Bitwig** is open (Windows locks loaded plugins, so they can't be replaced).
- Windows asks for admin permission **once per update run** (Program Files needs it).
- **Check for updates when Windows starts**: checks quietly ~20 s after startup and only shows a tray
  notification if something's new.

## Other plugins tab

Checks the **other companies' plugins** in your VST3 folder — only when you press **Check other plugins**.

- Reads each plugin's version straight from its file (nothing is loaded). A few plugins don't store it: those show **?**.
- Plugins from companies with their own updater (Waves Central, Native Access, Arturia, Plugin Alliance, IK, Auto-Tune
  Central, Melda, Kilohearts…) are grouped under **Updated by their own apps** instead of being looked up.
  **Check here** on one of them checks that whole company here too.
- For the rest it finds the plugin's **KVR Audio** page once (remembered) and reads the newest version from it.
  The first check of a big folder takes a few minutes; after that it's quick (answers are reused for 6 hours).
- **Get update** opens the update page in your browser. PluginUpdater never downloads or installs other companies' plugins.
- **Fix link…**: paste the right KVR page if it picked the wrong one, or any page (like the company's download page)
  for *Get update* to open.
- Untick a plugin to **hide** it (left out of the counts and the check). **Show hidden** brings them back.

## Plugin list

[PLUGINS.md](PLUGINS.md) lists every plugin with a screenshot. It updates itself every 6 hours when a plugin is new or has a new build.

## Notes

- Your data is in `%LOCALAPPDATA%\PluginUpdater` (settings, the last backup of each plugin/app, cache).
- Portable apps (Cubby, Quick Mark): the first time, it asks where the app lives. Files the app keeps in its
  own folder (like Cubby's settings) are left alone.
- Every plugin repo publishes its newest build as a `latest` release; that's what PluginUpdater installs.
