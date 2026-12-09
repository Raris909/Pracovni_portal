import 'dart:async';

import 'package:signalr_netcore/signalr_client.dart';

import '../config/app_config.dart';

/// Thin wrapper around the `/hubs/chat` SignalR connection (see `ChatHub.cs`).
///
/// Server contract: `JoinConversation(conversationId)` subscribes to the
/// conversation group, the server pushes `ReceiveMessage(message)` events.
class ChatHubClient {
  ChatHubClient({required Future<String?> Function() tokenProvider})
      : _tokenProvider = tokenProvider;

  final Future<String?> Function() _tokenProvider;
  final _messages = StreamController<Map<String, dynamic>>.broadcast();
  final Set<String> _joined = {};
  HubConnection? _connection;

  Stream<Map<String, dynamic>> get messages => _messages.stream;

  bool get isConnected => _connection?.state == HubConnectionState.Connected;

  Future<void> start() async {
    final connection = HubConnectionBuilder()
        .withUrl(
          AppConfig.chatHubUrl,
          options: HttpConnectionOptions(
            accessTokenFactory: () async => (await _tokenProvider()) ?? '',
          ),
        )
        .withAutomaticReconnect()
        .build();

    connection.on('ReceiveMessage', _onReceiveMessage);
    connection.onreconnected(({String? connectionId}) {
      // Group membership is lost on reconnect – join again.
      for (final id in _joined) {
        connection.invoke('JoinConversation', args: [id]).catchError((_) => null);
      }
    });

    await connection.start();
    _connection = connection;
  }

  Future<void> joinConversation(String conversationId) async {
    _joined.add(conversationId);
    await _connection?.invoke('JoinConversation', args: [conversationId]);
  }

  void _onReceiveMessage(List<Object?>? arguments) {
    if (arguments == null || arguments.isEmpty) return;
    final payload = arguments.first;
    if (payload is Map) {
      _messages.add(Map<String, dynamic>.from(payload));
    }
  }

  Future<void> dispose() async {
    final connection = _connection;
    _connection = null;
    try {
      for (final id in _joined) {
        await connection?.invoke('LeaveConversation', args: [id]);
      }
    } catch (_) {}
    try {
      await connection?.stop();
    } catch (_) {}
    await _messages.close();
  }
}
