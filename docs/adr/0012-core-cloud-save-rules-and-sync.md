# Cloud saves follow EA's saveFileCriteria and a three-way MD5 comparison

Status: Accepted

## Context
EA's catalog says which files are a game's cloud save in `cloudSaveConfigurationOverride` (`saveFileCriteria`), e.g.
`<exclude order="0">%Documents%/BFH/settings/*_profile</exclude><include order="1">%Documents%/BFH/settings/</include>`.
Paths are in the cloud's form, under a folder variable (`%Documents%`, `%SavedGames%`, `%ProgramData%`, ...). Rules
apply in `order`; the first match decides; a rule ending in `/` covers the folder; `*` and `?` match within one
segment. Some rules have no folder variable (BF3's bare `*.xml`). The cloud folder holds `manifest.xml`
(namespace `http://origin.com/cloudsaves/manifest`) listing each file's `href` (`content/<size>-<md5 hex>`, as EA's
client names it), size, MD5 (Base64, of the file itself; the cloud may serve it gzip-compressed), and `localName`
with `created`/`lastModified`. The cloud keeps whole seconds. Games rewrite their settings at every start, so the newer
file may just be defaults.

## Decision
- A rule without a folder variable matches nothing: there is nowhere it could be.
- Per file, compare local MD5, cloud MD5 and the MD5 recorded at the last sync: changed on one side wins there;
  changed on both, the newer wins (2 s slack) and the other is kept as a backup, the cloud winning without dates
  since every machine shares it; different and never synced is `Choose`, left to the user.
- Search folders are each include rule's folder up to its first wildcard, nested folders folded into their parent.

## Where
- `src/Snow.Core/Game/CloudSaveRules.cs` (`CloudSaveRules`, `CloudSaveManifest`, `CloudSaveSync`, `SaveSide`)
