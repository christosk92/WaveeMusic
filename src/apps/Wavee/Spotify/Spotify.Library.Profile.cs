// ── Spotify/Spotify.Library.Profile.cs — following a user profile ──────────────────────────────────────────────────────
//
// Role: SHELL (the write; the model half is Entities/User.Follow.cs)
// Owner: D3 (profile pages); O10 (the follow is an outbox action, offline plan §7.3)
// Spec: docs/plans/wavee/profile-pages-implementation.md Appendix D §3.4; offline-app-behaviour-implementation.md §7

namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        /// <summary>Follow or unfollow a user profile (Controls.FollowToggle via User.LibrarySeam), a no-op on your own
        /// profile. Optimistic (<see cref="UserFollowWrite"/>), written down in the outbox (offline plan 7.3: allowed
        /// offline, pending until delivered) and delivered through <see cref="Transport.FollowUsers"/>
        /// (Spotify.Library.Actions.cs). A double click coalesces: follow then unfollow leaves nothing to send.
        /// <para><b>NO SETTLE REFRESH</b> (the SetCollaborative toggle-bounce precedent, Spotify.Api.Playlist.cs): a profile
        /// GET a few hundred ms after the write can come back from a replica that has not seen it and flip the button back.
        /// The 200 is the answer; the next mount's Invalidate (ProfileAsk) reconciles the exact follower count.</para></summary>
        public static void FollowUser(string userUri, bool follow)
        {
            var scope = Entities.Current;
            if (scope is null || string.IsNullOrEmpty(userUri)) return;
            UserTable users = scope.Users;
            if (!users.TryGetSlot(userUri.AsSpan(), out int slot) || slot == scope.MeSlot) return;
            var user = new User(slot);
            if (user.IsCurrentUser || user.IsFollowedByViewer == follow) return;
            if (!TakesActions(scope) || !Egress.Admits(users.Id[slot])) { Unavailable(); return; }
            FollowSnapshot snap = UserFollowWrite.Apply(users, slot, follow);
            if (!s_followSnaps.ContainsKey(slot)) s_followSnaps[slot] = (userUri, snap);   // the row as the server left it
            Entities.Publish();
            _ = EnqueueFollow(userUri, follow);
        }
    }
}
