import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/signalr_service.dart';
import '../../../core/storage/token_storage.dart';
import '../data/chat_repository.dart';
import '../domain/chat_models.dart';

/// Messages of one conversation: loaded over REST, delivered instantly through SignalR.
/// A light REST poll runs alongside as a safety net, so messages always arrive even when
/// the hub connection is unavailable or silently stalls.
class ChatRoomNotifier extends AutoDisposeFamilyAsyncNotifier<List<ChatMessage>, String> {
  static const _hubStartTimeout = Duration(seconds: 10);
  static const _pollInterval = Duration(seconds: 5);

  ChatHubClient? _hub;
  StreamSubscription<Map<String, dynamic>>? _subscription;
  Timer? _pollTimer;
  bool _disposed = false;

  ChatRepository get _repo => ref.read(chatRepositoryProvider);

  @override
  Future<List<ChatMessage>> build(String conversationId) async {
    ref.onDispose(_shutdown);
    final messages = await _repo.getMessages(conversationId);
    unawaited(_connect(conversationId));
    _pollTimer = Timer.periodic(_pollInterval, (_) => _refresh());
    return messages;
  }

  Future<void> _connect(String conversationId) async {
    if (_disposed) return;
    // Resolve dependencies up front: `ref` must not be used once the provider is disposed.
    final storage = ref.read(tokenStorageProvider);
    final hub = ChatHubClient(
      tokenProvider: () async => (await storage.read())?.accessToken,
    );
    try {
      await hub.start().timeout(_hubStartTimeout);
      if (_disposed) {
        await hub.dispose();
        return;
      }
      _hub = hub;
      _subscription = hub.messages.listen((json) {
        try {
          final message = ChatMessage.fromJson(json);
          if (message.conversationId == conversationId) _merge(message);
        } catch (e) {
          if (kDebugMode) debugPrint('[chat] could not parse pushed message: $e');
        }
      });
      await hub.joinConversation(conversationId);
      if (kDebugMode) debugPrint('[chat] SignalR connected, joined $conversationId');
      await _refresh(); // catch up with anything sent while connecting
    } catch (e) {
      if (kDebugMode) debugPrint('[chat] SignalR unavailable, using polling only: $e');
      await hub.dispose();
    }
  }

  Future<void> _refresh() async {
    if (_disposed) return;
    try {
      final fresh = await _repo.getMessages(arg);
      if (_disposed) return;
      final known = state.valueOrNull ?? const <ChatMessage>[];
      for (final m in fresh) {
        if (!known.any((k) => k.id == m.id)) _merge(m);
      }
    } catch (_) {
      // Transient network errors are ignored; the next tick retries.
    }
  }

  void _merge(ChatMessage message) {
    if (_disposed) return;
    final current = state.valueOrNull ?? const <ChatMessage>[];
    if (current.any((m) => m.id == message.id)) return;
    final next = [...current, message]..sort((a, b) => a.sentAt.compareTo(b.sentAt));
    state = AsyncData(next);
  }

  /// Sends over REST; the echo from SignalR/polling is de-duplicated by message id.
  Future<void> send(String content) async {
    final saved = await _repo.sendMessage(arg, content);
    _merge(saved);
  }

  void _shutdown() {
    _disposed = true;
    _pollTimer?.cancel();
    _subscription?.cancel();
    _hub?.dispose();
  }
}

final chatRoomProvider = AsyncNotifierProvider.autoDispose
    .family<ChatRoomNotifier, List<ChatMessage>, String>(ChatRoomNotifier.new);
