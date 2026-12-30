import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:signalr_netcore/signalr_client.dart';

import '../../../core/config/app_config.dart';
import '../../../core/network/api_client.dart';
import '../../auth/presentation/auth_controller.dart';
import 'notification_settings_screen.dart';

const _path = '/api/notifications';

// The badge and the open inbox share a single connection for this session.
final _changes = StreamProvider.autoDispose<int>((ref) {
  final token = ref.watch(authControllerProvider.select((s) => s.session?.accessToken));
  if (token == null) return const Stream<int>.empty();

  final events = StreamController<int>();
  var revision = 0;
  void sync() {
    if (!events.isClosed) events.add(++revision);
  }

  final hub = HubConnectionBuilder()
      .withUrl(
        AppConfig.notificationHubUrl,
        options: HttpConnectionOptions(accessTokenFactory: () async => token),
      )
      .withAutomaticReconnect()
      .build();
  hub.on('NotificationsChanged', (_) => sync());

  Future<void> connect() async {
    if (hub.state != HubConnectionState.Disconnected) return;
    try {
      await hub.start();
      if (events.isClosed) await hub.stop();
    } catch (_) {
      // The timer also covers initial connection failures.
    }
  }

  unawaited(connect());
  final timer = Timer.periodic(const Duration(seconds: 30), (_) {
    if (hub.state != HubConnectionState.Connected) {
      sync();
      unawaited(connect());
    }
  });
  Future<void> disconnect() async {
    try {
      await hub.stop();
    } catch (_) {
      // The transport can already be closed when the session ends.
    }
  }

  ref.onDispose(() {
    timer.cancel();
    unawaited(events.close());
    unawaited(disconnect());
  });
  return events.stream;
});

final _unread = FutureProvider.autoDispose<int>((ref) async {
  if (ref.watch(authControllerProvider).user == null) return 0;
  ref.watch(_changes);
  final response = await ref.watch(dioProvider).get<int>('$_path/unread-count');
  return response.data ?? 0;
});

class NotificationBell extends ConsumerWidget {
  const NotificationBell({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final count = ref.watch(_unread).valueOrNull ?? 0;
    return IconButton(
      tooltip: 'Oznámení, nepřečtených $count',
      onPressed: () => context.push('/notifications'),
      icon: Badge.count(
        count: count,
        isLabelVisible: count > 0,
        child: const Icon(Icons.notifications_outlined),
      ),
    );
  }
}

class NotificationsScreen extends ConsumerStatefulWidget {
  const NotificationsScreen({super.key});

  @override
  ConsumerState<NotificationsScreen> createState() => _NotificationsScreenState();
}

class _NotificationsScreenState extends ConsumerState<NotificationsScreen> {
  static const _size = 20;
  List<Map<String, dynamic>> _items = [];
  bool _busy = false;
  bool _syncPending = false;
  bool _more = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  void _sync() {
    if (_busy) {
      _syncPending = true;
    } else {
      unawaited(_load(remote: true));
    }
  }

  void _finish() {
    if (!mounted) return;
    setState(() => _busy = false);
    if (_syncPending) {
      _syncPending = false;
      _sync();
    }
  }

  Future<void> _load({bool append = false, bool remote = false}) async {
    if (_busy) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final size = remote ? _items.length.clamp(_size, 99).toInt() : _size;
      final result = await apiCall(() => ref.read(dioProvider).get<List<dynamic>>(
            _path,
            queryParameters: {'offset': append ? _items.length : 0, 'limit': size + 1},
          ));
      if (!mounted) return;
      final rows = result.data!.cast<Map<String, dynamic>>();
      setState(() {
        _more = rows.length > size;
        _items = [if (append) ..._items, ...rows.take(size)];
      });
      if (!remote) ref.invalidate(_unread);
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      _finish();
    }
  }

  Future<void> _read([Map<String, dynamic>? item]) async {
    if (_busy) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      if (item?['isRead'] != true) {
        final action = item == null ? 'read-all' : "${item['id']}/read";
        await apiCall(() => ref.read(dioProvider).put<void>('$_path/$action'));
        if (!mounted) return;
        ref.invalidate(_unread);
        setState(() {
          for (final row in _items) {
            if (item == null || item['id'] == row['id']) row['isRead'] = true;
          }
        });
      }
      if (!mounted || item == null) return;
      final chat = item['conversationId'];
      final application = item['applicationId'];
      if (chat != null) {
        await context.push('/conversations/$chat');
      } else if (application != null) {
        await context.push('/notifications/applications/$application');
      }
    } on ApiException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      _finish();
    }
  }

  @override
  Widget build(BuildContext context) {
    ref.listen(_changes, (_, next) => next.whenData((_) => _sync()));
    return Scaffold(
      appBar: AppBar(
        title: const Text('Oznámení'),
        actions: [
          IconButton(
            tooltip: 'Nastavení oznámení',
            icon: const Icon(Icons.tune),
            onPressed: () => Navigator.of(context).push(
              MaterialPageRoute<void>(builder: (_) => const NotificationSettingsScreen()),
            ),
          ),
          IconButton(
            tooltip: 'Označit vše jako přečtené',
            onPressed: _busy || _items.isEmpty ? null : () => _read(),
            icon: const Icon(Icons.done_all),
          ),
        ],
      ),
      body: RefreshIndicator(
        onRefresh: () => _load(),
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          children: [
            if (_busy) const LinearProgressIndicator(),
            if (_error != null)
              ListTile(
                title: Text(_error!),
                trailing: IconButton(icon: const Icon(Icons.refresh), onPressed: () => _load()),
              )
            else if (!_busy && _items.isEmpty)
              const ListTile(title: Text('Zatím nemáte žádná oznámení.')),
            for (final item in _items) _tile(item),
            if (_more)
              TextButton(
                onPressed: _busy ? null : () => _load(append: true),
                child: const Text('Načíst starší'),
              ),
          ],
        ),
      ),
    );
  }

  Widget _tile(Map<String, dynamic> item) {
    final date = DateTime.parse(item['createdAt'] as String).toLocal();
    final locale = MaterialLocalizations.of(context);
    final time = locale.formatTimeOfDay(TimeOfDay.fromDateTime(date));
    final unread = item['isRead'] == false;
    return ListTile(
      leading: Icon(
        unread ? Icons.mark_email_unread_outlined : Icons.drafts_outlined,
        semanticLabel: unread ? 'Nepřečtené' : 'Přečtené',
      ),
      tileColor: unread ? Theme.of(context).colorScheme.primaryContainer : null,
      title: Text(item['title'] as String),
      subtitle: Text("${item['context']}\n${locale.formatMediumDate(date)} · $time"),
      onTap: () => _read(item),
    );
  }
}
