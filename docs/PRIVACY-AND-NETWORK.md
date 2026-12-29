# What Islet does with your network and your data

No account. No sign-up. No telemetry of any kind. Islet uses the
network only for things you ask for. It asks GitHub whether a newer
release exists, and fetches it if you say so; the automatic half of that is off until you
switch it on. It contacts `speed.cloudflare.com` while a speed test that you pressed Run on
is running. And it downloads the speech engine for dictation from GitHub and its model from
Hugging Face, once, when you press Download on that page. What you say is never sent. The
translator in Text tools comes from the same two places in the same way, and what you translate
is never sent either.

Three more are off until you choose something. For the **weather**, `open-meteo.com` gets the
position of the town you chose, when you open the island. For the **words of a song**, `lrclib.net`
gets its name, artist, album and length, while that page is open. For a **live calendar**, Islet
reads the private address you pasted, over https, every 30 minutes unless you change it.

One part accepts connections: the phone deck. It is off, and when you switch it on it still
stays closed until you press a button that says what it does. Then it listens on your home
network, and only phones you allowed can use it. It sends nothing to the internet.

The phone opens a page from GitHub Pages once, and looks there now and then for a newer one, so
GitHub sees that phone's internet address as with any web page. It is told nothing about the PC:
the PC's address and the code are in the part of the link that browsers never send. The phone
and the PC then talk over your own network only, on one port, TCP and UDP.

A phone can be allowed two things more, each off until you tick it for that phone. **Copied text**:
the phone can put text on the PC's clipboard, and, with a second switch, ask for what is copied on
the PC. The PC looks at its clipboard only at that moment and keeps nothing. What a password manager
marks as secret is not given out, and nothing is while the PC is locked. **Mouse and keyboard**: the
phone can do whatever you can do at the PC, so give it only to a phone of your own. The PC shows it
while it lasts, and one press ends it.

If the PC gets another address, the phone's page looks for it on the network it was last seen in,
after ten seconds without it and at most once in two minutes. It only accepts the PC it knows.

The phone deck can also call another PC with Islet, over the same port, when you press a button for
it. It listens to nothing for that.

Islet does not require administrator. The one exception is `Islet.Sensors.exe`,
a separate executable that asks your laptop's firmware about its fans. As Islet
starts it, it only reads, and it exits when Islet exits. If you never switch fan
readings on, it never runs.

That executable does contain unfinished fan control. It is switched off: Islet never
passes the flag that enables it, and no fan command has ever been sent to a real
machine. It stays off because the fan reading did not follow temperature on the one
laptop tried, so nothing could confirm that a change had worked.

## Updates

Settings → **Look for new versions** turns on a check that runs at most once a day,
never on a metered connection, and sends nothing but the word "Islet" as a
User-Agent. It is off until you switch it on. Either way the button below it checks
on demand and does the whole thing: download, check, restart.

An update is refusable. **Skip this version** is remembered and that release is
never offered again; the next one still is.

Two honest limits.

The downloads are **not code-signed** — Islet has no code-signing certificate, so
Windows warns about an unknown publisher. Islet checks each download against the
`.sha256` published beside it, which proves the file arrived whole and nothing more:
the checksum comes from the same server as the file, so it is not evidence that the
release is genuine. Islet is not in winget, so there is no independent second check
to offer you yet.

And Islet only replaces itself where it can tell how it got there. A copy Setup
installed gets the new installer; a copy you unzipped gets its folder swapped, with
the old one kept until the new one has started. Anywhere else — a build folder, a
read-only location, somewhere it cannot work out — it opens the release page and
writes nothing.
