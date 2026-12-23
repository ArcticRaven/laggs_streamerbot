# Setting up your bot

The bot lives inside a program called Streamer.bot. You control it from a panel inside OBS. None of these steps starts a stream.

## 1. Put the folder in place

Copy the whole **LaggieoBot** folder to the C: drive, so it becomes `C:\LaggieoBot`. Don't put it in OneDrive, Google Drive or Dropbox: syncing can damage its files.

Double-click **make-shortcuts**. You get two shortcuts on your desktop: **Streamer.bot**, and **Restart the bot** for when something gets stuck.

Windows may warn you the first time because it doesn't know the program. Choose **More info**, then **Run anyway**.

## 2. Open Streamer.bot and sign in to Twitch

1. Open **Streamer.bot**. Don't run it as administrator.
2. Go to **Platforms**, **Twitch**, **Accounts**. Next to **Broadcaster Account** press **Login** and use your own channel.
3. If you made a second Twitch account for the bot to talk with, press **Login** next to **Bot Account** too. Without one, the bot talks as you.
4. Go to **Platforms**, **Twitch**, **Settings** and find **Present Viewers**. Tick **Live Update** and move the slider to 1 minute. Watch time needs this.

## 3. Connect OBS

1. In OBS, open **Tools**, **WebSocket Server Settings**. Tick **Enable WebSocket server**. Press **Show Connect Info** and copy the password.
2. In Streamer.bot, go to **Stream Apps**, **OBS**. Right-click the empty list and choose **Add**. Leave the host and port alone (127.0.0.1 and 4455), choose version 5, paste the password, and tick **Auto Connect on Startup** and **Reconnect on Disconnect**.

## 4. Add the panel to OBS

1. In OBS, open **Docks**, **Custom Browser Docks**.
2. Type **Bot** as the name and this as the URL: `file:///C:/LaggieoBot/bot/panel.html`. Press **Apply**.
3. Drag the new dock wherever you like it.

## 5. Follow First steps

In the panel, open **Menu**, pick **Settings** and open **First steps**. It checks what it can by itself and lists the rest: the alert overlay, your Editors, your links, the word lists and your mic.

## 6. Turn off your old bots

Do this once you've tried a few commands and you're happy. Until then two bots may answer the same command.

## If something goes wrong

- **The bot is quiet:** look at the lights at the top of Home. A red one says what to do.
- **It's stuck:** use **Restart the bot** on your desktop. Your stream and OBS keep running.
- **You changed something by accident:** press **Undo** at the top of the panel.
- **An update broke something:** open **Settings**, then **Updates**, and go back to the version before.

Never share the folders `data` and `Streamer.bot\data`. They hold your sign-ins and what the bot knows about your viewers.
