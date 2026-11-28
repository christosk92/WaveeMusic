# Wavee media origin

Media the package does not carry lives on **`https://media.cproducts.dev`**: a public Cloudflare R2 bucket, `wavee-media`,
behind its custom domain (zone cproducts.dev). Egress is free, and every byte left out of the MSIX is a byte no install
downloads with every update. CORS allows `GET` and `HEAD` from any origin, with `Range`. Health: `/_health/hello.txt`.

## Keys: one version, one folder, never overwritten

```
wavee/<semver>/notes/<file>             a release's What's new media: the motion WebP, a video (the posters stay in the package too)
wavee/<semver>/app/<area>/<path>        media that version of the app fetches at runtime: settings-explain/<theme>/<mode>/<clip>.webp
wavee/<semver>/promo/<file>             promo videos, trailers, covers of the feature that shipped in <semver>
_health/                                the only mutable files
```

- `<semver>` is the release's version without the build number (`0.4.0`), the same as its tag `wavee-v<semver>` and its
  folder `ops/release/wavee/<semver>/`. A dev build reads the folder of the release it is the next build of.
- **Immutable.** Every key is uploaded once with `Cache-Control: public, max-age=31536000, immutable`. A changed file is a new
  name, or the next version's folder. The app's media of every version is published again under that version, so a clip
  never changes under an installed build.
- `.webp .png .jpg .jpeg .mp4` only (no GIF), with the right `Content-Type`.

## What the app fetches, and when

| What | Package | Origin | Fallback | When |
|---|---|---|---|---|
| What's new stills (an image's `src`/`srcLight`, a motion's or video's `poster`) | yes, the running release's (`Assets/whatsnew/media`) | `notes/` | the release asset of the same name | another release's, with its document |
| What's new motion (`kind: "motion"` WebP) | no | `notes/` | the release asset of the same name | when a card or the viewer shows it; the poster shows until it lands |
| Settings explainer clips | each clip's first frame (`<clip>.still.webp`) | `app/settings-explain/` | none: the still stays | the first time a tip shows it |

Fetched files land in the profile's cache (`cache\whatsnew\<semver>\media\`, `cache\media\<semver>\app\`) and are read from
there afterwards, offline too. A request carries no id, cookie or account data (`PRIVACY.md`). The root is build-time metadata
(`Wavee.csproj` `WaveeMediaBaseUrl`, `pack-wavee-msix.ps1 -MediaBaseUrl`): the local release harness packs a build that reads
`http://127.0.0.1:8099/media/`.

## Publishing

`Publish-WaveeMedia.ps1` takes a version, a source folder and an area. It HEADs every key first: a key that holds the same
bytes (R2's ETag is the object's MD5) is skipped, a key that holds other bytes stops the run before anything is uploaded. Then
it uploads with wrangler, checks each key answers 200 with those bytes and the immutable header, and writes a manifest (key,
url, file, bytes, sha256, md5, content type, status).

```powershell
# what would happen (read-only HEADs, no upload)
powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.4.0 -Source artifacts\release\0.4.0\notes\media -Area notes -DryRun
powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.4.0 -Source src\apps\Wavee\assets\settings-explain -Area app -Prefix settings-explain -DryRun

# a trailer for the site (ask the owner first: an upload is public and cached for a year)
powershell -File ops\media\Publish-WaveeMedia.ps1 -Version 0.4.0 -Source C:\promo\mix -Area promo
```

Wrangler uses the operator's existing OAuth login (`npx wrangler whoami`; else `npx wrangler login`). No token is read, stored
or printed. Exit codes: 0 done, 1 usage, 2 a key holds other bytes (nothing uploaded), 3 an upload or a check failed.

**The release runner does this itself** (`docs/guide/releasing-wavee.md`, step `media`, before `release`): the notes' media
from `<staging>\notes\media` and the explainer clips from `src\apps\Wavee\assets\settings-explain`, both under the release's
version, with the crash Worker's wrangler, manifests in `<staging>\media-*.json`. Before that, the notes step's validator
(`Wavee.ReleaseTool validate --media-base`) refuses a highlight whose key already holds other bytes.

Check one by hand: `curl.exe -sI https://media.cproducts.dev/wavee/0.4.0/notes/<file>` (200, the content type,
`cache-control: public, max-age=31536000, immutable`).
