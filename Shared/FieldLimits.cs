namespace Laneway.Api;

public static class FieldLimits
{
    public const int WorkspaceName = 100;
    public const int WorkspaceDescription = 1000;
    public const int BoardName = 100;
    public const int BoardDescription = 1000;
    public const int ListName = 100;
    public const int LabelName = 50;
    public const int CardTitle = 500;
    public const int CardDescription = 10000;
    public const int ChecklistName = 100;
    public const int CheckItemName = 500;
    public const int CheckItemsPerChecklist = 200;
    public const int AttachmentName = 256;
    public const int AttachmentFileName = 256;
    public const int AttachmentUrl = 2048;
    public const int AttachmentMimeType = 255;
    public const int AttachmentObjectKey = 512;
    public const int AttachmentBytes = 10 * 1024 * 1024;
    public const int AttachmentsPerCard = 100;
    public const int CommentText = 10000;
    public const int CardsPerCopy = 5000;
    public const int FilesPerCopy = 5000;
    public const int OpenCardsPerBoard = 5000;
    public const int OpenListsPerBoard = 500;
    public const int LabelsPerBoard = 1000;
    public const int LabelsPerCard = 100;
    public const int SessionUserAgent = 256;
    public const int ExternalLoginSubject = 255;
    public const int UserFirstName = 50;
    public const int UserLastName = 50;
    public const int Username = 50;
    public const int UserEmail = 255;
    public const int UserBio = 500;
    public const int UserLocation = 300;
    public const int UserPhoneNumber = 20;
    public const int UserTimeZone = 50;
    public const int UserLanguage = 10;
}
