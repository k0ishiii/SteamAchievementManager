/* Copyright (c) 2024 Rick (rick 'at' gibbed 'dot' us)
 *
 * This software is provided 'as-is', without any express or implied
 * warranty. In no event will the authors be held liable for any damages
 * arising from the use of this software.
 *
 * Permission is granted to anyone to use this software for any purpose,
 * including commercial applications, and to alter it and redistribute it
 * freely, subject to the following restrictions:
 *
 * 1. The origin of this software must not be misrepresented; you must not
 *    claim that you wrote the original software. If you use this software
 *    in a product, an acknowledgment in the product documentation would
 *    be appreciated but is not required.
 *
 * 2. Altered source versions must be plainly marked as such, and must not
 *    be misrepresented as being the original software.
 *
 * 3. This notice may not be removed or altered from any source
 *    distribution.
 */

using System;
using System.Runtime.InteropServices;

namespace SAM.API.Interfaces
{
    /// <summary>
    /// The vtable of <c>ISteamFriends</c>, interface version <c>SteamFriends017</c>: all 80 slots, in
    /// declaration order (no method of this version is overloaded, so the MSVC order is the declared one).
    /// </summary>
    /// <remarks>
    /// Source: <c>public/steam/isteamfriends.h</c> of Steamworks SDK 1.61, the last SDK whose
    /// <c>STEAMFRIENDS_INTERFACE_VERSION</c> is <c>SteamFriends017</c> (mirror: github.com/rlabrecque/SteamworksSDK,
    /// commit 1b9765621f), checked against Proton 10.0's <c>lsteamclient/winISteamFriends.c</c>, whose
    /// Windows vtable for this version lists the same 80 functions in the same order. SAM calls only
    /// <see cref="GetPersonaName"/> (slot 0) and <see cref="GetMediumFriendAvatar"/> (slot 35), both reads.
    /// <c>SteamFriends018</c> dropped <c>SetPersonaName</c> and <c>GetUserRestrictions</c>, which moves every
    /// later slot, so these offsets hold for 017 only.
    /// </remarks>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct ISteamFriends017
    {
        public IntPtr GetPersonaName;
        public IntPtr SetPersonaName;
        public IntPtr GetPersonaState;
        public IntPtr GetFriendCount;
        public IntPtr GetFriendByIndex;
        public IntPtr GetFriendRelationship;
        public IntPtr GetFriendPersonaState;
        public IntPtr GetFriendPersonaName;
        public IntPtr GetFriendGamePlayed;
        public IntPtr GetFriendPersonaNameHistory;
        public IntPtr GetFriendSteamLevel;
        public IntPtr GetPlayerNickname;
        public IntPtr GetFriendsGroupCount;
        public IntPtr GetFriendsGroupIDByIndex;
        public IntPtr GetFriendsGroupName;
        public IntPtr GetFriendsGroupMembersCount;
        public IntPtr GetFriendsGroupMembersList;
        public IntPtr HasFriend;
        public IntPtr GetClanCount;
        public IntPtr GetClanByIndex;
        public IntPtr GetClanName;
        public IntPtr GetClanTag;
        public IntPtr GetClanActivityCounts;
        public IntPtr DownloadClanActivityCounts;
        public IntPtr GetFriendCountFromSource;
        public IntPtr GetFriendFromSourceByIndex;
        public IntPtr IsUserInSource;
        public IntPtr SetInGameVoiceSpeaking;
        public IntPtr ActivateGameOverlay;
        public IntPtr ActivateGameOverlayToUser;
        public IntPtr ActivateGameOverlayToWebPage;
        public IntPtr ActivateGameOverlayToStore;
        public IntPtr SetPlayedWith;
        public IntPtr ActivateGameOverlayInviteDialog;
        public IntPtr GetSmallFriendAvatar;
        public IntPtr GetMediumFriendAvatar;
        public IntPtr GetLargeFriendAvatar;
        public IntPtr RequestUserInformation;
        public IntPtr RequestClanOfficerList;
        public IntPtr GetClanOwner;
        public IntPtr GetClanOfficerCount;
        public IntPtr GetClanOfficerByIndex;
        public IntPtr GetUserRestrictions;
        public IntPtr SetRichPresence;
        public IntPtr ClearRichPresence;
        public IntPtr GetFriendRichPresence;
        public IntPtr GetFriendRichPresenceKeyCount;
        public IntPtr GetFriendRichPresenceKeyByIndex;
        public IntPtr RequestFriendRichPresence;
        public IntPtr InviteUserToGame;
        public IntPtr GetCoplayFriendCount;
        public IntPtr GetCoplayFriend;
        public IntPtr GetFriendCoplayTime;
        public IntPtr GetFriendCoplayGame;
        public IntPtr JoinClanChatRoom;
        public IntPtr LeaveClanChatRoom;
        public IntPtr GetClanChatMemberCount;
        public IntPtr GetChatMemberByIndex;
        public IntPtr SendClanChatMessage;
        public IntPtr GetClanChatMessage;
        public IntPtr IsClanChatAdmin;
        public IntPtr IsClanChatWindowOpenInSteam;
        public IntPtr OpenClanChatWindowInSteam;
        public IntPtr CloseClanChatWindowInSteam;
        public IntPtr SetListenForFriendsMessages;
        public IntPtr ReplyToFriendMessage;
        public IntPtr GetFriendMessage;
        public IntPtr GetFollowerCount;
        public IntPtr IsFollowing;
        public IntPtr EnumerateFollowingList;
        public IntPtr IsClanPublic;
        public IntPtr IsClanOfficialGameGroup;
        public IntPtr GetNumChatsWithUnreadPriorityMessages;
        public IntPtr ActivateGameOverlayRemotePlayTogetherInviteDialog;
        public IntPtr RegisterProtocolInOverlayBrowser;
        public IntPtr ActivateGameOverlayInviteDialogConnectString;
        public IntPtr RequestEquippedProfileItems;
        public IntPtr BHasEquippedProfileItem;
        public IntPtr GetProfileItemPropertyString;
        public IntPtr GetProfileItemPropertyUint;
    }
}
