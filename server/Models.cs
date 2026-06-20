using System;

public record RegReq(string PhoneNumber);
public record VerifyReq(string PhoneNumber, string Code, string Password);
public record LoginReq(string PhoneNumber, string Password);
public record AuthResponse(int Id, string Username, string Phone, string Token, string? AvatarUrl);
public record ApiMessage(string Message);
public record ApiError(string Message);
public record SearchUserResponse(int Id, string Username, string Phone, string? AvatarUrl);
public record ChangeUsernameReq(string NewUsername);
public record BlockReq(int TargetUserId);
public record DeleteMsgReq(int MessageId, bool ForEveryone);
public record CheckBlockResponse(bool AmIBlocked, bool DidIBlock);
public record MsgDto(int Id, int SenderId, int ReceiverId, string Text, DateTime CreatedAtUtc, bool IsRead);
public record AppVersionInfo(string LatestVersion, string UpdateUrl, bool IsMandatory, string Sha256 = "");
public record UpdatePrivacyReq(bool HidePhoneNumber);
public record DeleteChatReq(int TargetUserId, bool ForEveryone); // НОВИЙ РЕКОРД ДЛЯ ВИДАЛЕННЯ ЧАТУ