import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/company_avatar.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/chat_repository.dart';
import '../../notifications/presentation/notifications_screen.dart';

class ConversationsScreen extends ConsumerWidget {
  const ConversationsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final conversations = ref.watch(conversationsProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Konverzace s HR'),actions: const [NotificationBell()],),
      body: conversations.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(conversationsProvider)),
        data: (list) => RefreshIndicator(
          onRefresh: () async {
            ref.invalidate(conversationsProvider);
            await ref.read(conversationsProvider.future);
          },
          child: list.isEmpty
              ? ListView(children: const [
                  SizedBox(
                    height: 360,
                    child: EmptyView(
                      icon: Icons.chat_bubble_outline,
                      title: 'Zatím žádné konverzace',
                      message: 'Chat s HR se otevře po odeslání přihlášky na pracovní nabídku.',
                    ),
                  ),
                ])
              : ListView.separated(
                  physics: const AlwaysScrollableScrollPhysics(),
                  itemCount: list.length,
                  separatorBuilder: (_, __) => const Divider(height: 1),
                  itemBuilder: (context, i) {
                    final c = list[i];
                    return ListTile(
                      leading: CompanyAvatar(name: c.companyName),
                      title: Text(c.companyName, maxLines: 1, overflow: TextOverflow.ellipsis),
                      subtitle: Text(
                        c.lastMessage == null
                            ? c.jobTitle
                            : '${c.jobTitle}\n${c.lastMessage}',
                        maxLines: 2,
                        overflow: TextOverflow.ellipsis,
                      ),
                      isThreeLine: c.lastMessage != null,
                      trailing: Text(formatRelative(c.lastActivity)),
                      onTap: () async {
                        await context.push('/conversations/${c.id}');
                        ref.invalidate(conversationsProvider);
                      },
                    );
                  },
                ),
        ),
      ),
    );
  }
}
