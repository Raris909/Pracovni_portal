import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../domain/chat_models.dart';

class ChatRepository {
  ChatRepository(this._dio);

  final Dio _dio;

  /// `GET /api/chat/conversations`
  Future<List<Conversation>> getConversations() => apiCall(() async {
        final r = await _dio.get<List<dynamic>>('/api/chat/conversations');
        return r.data!.map((e) => Conversation.fromJson(e as Map<String, dynamic>)).toList()
          ..sort((a, b) => b.lastActivity.compareTo(a.lastActivity));
      });

  /// `GET /api/chat/conversations/{id}/messages` (chronological order).
  Future<List<ChatMessage>> getMessages(String conversationId) => apiCall(() async {
        final r = await _dio.get<List<dynamic>>(
          '/api/chat/conversations/$conversationId/messages',
          queryParameters: {'limit': 200},
        );
        return r.data!.map((e) => ChatMessage.fromJson(e as Map<String, dynamic>)).toList();
      });

  /// `POST /api/chat/conversations/{id}/messages` – persisted, then broadcast via SignalR.
  Future<ChatMessage> sendMessage(String conversationId, String content) => apiCall(() async {
        final r = await _dio.post<Map<String, dynamic>>(
          '/api/chat/conversations/$conversationId/messages',
          data: {'content': content.trim()},
        );
        return ChatMessage.fromJson(r.data!);
      });
}

final chatRepositoryProvider =
    Provider<ChatRepository>((ref) => ChatRepository(ref.watch(dioProvider)));

final conversationsProvider = FutureProvider.autoDispose<List<Conversation>>(
    (ref) => ref.watch(chatRepositoryProvider).getConversations());
