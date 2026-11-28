---
kind: changed
issues: []
contract: additive
contract-note: "ExplainerProps gains optional StillPath (the clip's packaged first frame) and ClipKey (its place on the media origin, fetched by SettingsExplain.ClipLayer)"
---
**A smaller download: What's new animations and settings clips now come from Wavee's media host.** Every update carried the
full What's new animations, the clips behind the explanation badges in Settings, and the offline demo's sample data that no
listener uses. The app now ships only a still of each animation and clip (the What's new poster, each clip's first frame),
shows it at once and offline, and fetches the animation or clip from `media.cproducts.dev` the first time you open it, then
keeps it on your PC; it plays over its still without a jump. The installed app is about 14 MB smaller, about 7 MB less to
download per update. All themes.
