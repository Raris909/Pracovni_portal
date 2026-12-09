/// `ChatConversationResponse`.
class Conversation {
  const Conversation({
    required this.id,
    required this.applicationId,
    required this.jobTitle,
    required this.companyName,
    required this.createdAt,
    this.lastMessage,
    this.lastMessageAt,
  });

  final String id;
  final String applicationId;
  final String jobTitle;
  final String companyName;
  final String? lastMessage;
  final DateTime? lastMessageAt;
  final DateTime createdAt;

  DateTime get lastActivity => lastMessageAt ?? createdAt;

  factory Conversation.fromJson(Map<String, dynamic> json) => Conversation(
        id: json['id'] as String,
        applicationId: json['applicationId'] as String,
        jobTitle: json['jobTitle'] as String,
        companyName: json['companyName'] as String,
        lastMessage: json['lastMessage'] as String?,
        lastMessageAt: json['lastMessageAt'] == null
            ? null
            : DateTime.parse(json['lastMessageAt'] as String),
        createdAt: DateTime.parse(json['createdAt'] as String),
      );
}

/// `ChatMessageResponse` – also the payload of the SignalR `ReceiveMessage` event.
class ChatMessage {
  const ChatMessage({
    required this.id,
    required this.conversationId,
    required this.senderId,
    required this.senderName,
    required this.content,
    required this.sentAt,
  });

  final String id;
  final String conversationId;
  final String senderId;
  final String senderName;
  final String content;
  final DateTime sentAt;

  factory ChatMessage.fromJson(Map<String, dynamic> json) => ChatMessage(
        id: json['id'] as String,
        conversationId: json['conversationId'] as String,
        senderId: json['senderId'] as String,
        senderName: (json['senderName'] as String?) ?? '',
        content: (json['content'] ?? json['body'] ?? '') as String,
        sentAt: DateTime.parse(json['sentAt'] as String),
      );
}
