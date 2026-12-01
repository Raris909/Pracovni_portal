import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/application_repository.dart';
import '../domain/application_model.dart';

Future<void> showInterviewBookingSheet(
    BuildContext context, String applicationId, ApplicationStage stage) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    showDragHandle: true,
    builder: (_) => DraggableScrollableSheet(
      expand: false,
      initialChildSize: 0.7,
      maxChildSize: 0.95,
      builder: (context, controller) => InterviewBookingSheet(
        applicationId: applicationId,
        stage: stage,
        scrollController: controller,
      ),
    ),
  );
}

class InterviewBookingSheet extends ConsumerStatefulWidget {
  const InterviewBookingSheet({
    super.key,
    required this.applicationId,
    required this.stage,
    this.scrollController,
  });

  final String applicationId;
  final ApplicationStage stage;
  final ScrollController? scrollController;

  @override
  ConsumerState<InterviewBookingSheet> createState() => _InterviewBookingSheetState();
}

class _InterviewBookingSheetState extends ConsumerState<InterviewBookingSheet> {
  bool _busy = false;

  (String, String) get _key => (widget.applicationId, widget.stage.stageId);

  void _refreshAll() {
    ref
      ..invalidate(interviewOverviewProvider(_key))
      ..invalidate(applicationDetailProvider(widget.applicationId));
  }

  Future<void> _run(Future<void> Function() action, String successMessage) async {
    setState(() => _busy = true);
    try {
      await action();
      _refreshAll();
      if (mounted) showSnack(context, successMessage);
    } on ApiException catch (e) {
      // 409 = slot taken meanwhile / overlapping interview – reload the offer.
      _refreshAll();
      if (mounted) {
        showSnack(
            context,
            e.isConflict
                ? 'Termín už není dostupný nebo se překrývá s jiným pohovorem. Vyberte jiný.'
                : e.message,
            error: true);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _book(InterviewSlot slot) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Rezervovat termín?'),
        content: Text(formatDateTime(slot.startsAt)),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Zrušit')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Rezervovat')),
        ],
      ),
    );
    if (ok != true) return;
    await _run(
      () => ref
          .read(applicationRepositoryProvider)
          .bookSlot(widget.applicationId, widget.stage.stageId, slot.id),
      'Termín pohovoru byl rezervován.',
    );
  }

  Future<void> _cancel(InterviewBooking booking) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Zrušit rezervaci?'),
        content: Text(formatDateTime(booking.startsAt)),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Ponechat')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Zrušit rezervaci')),
        ],
      ),
    );
    if (ok != true) return;
    await _run(
      () => ref
          .read(applicationRepositoryProvider)
          .cancelBooking(widget.applicationId, widget.stage.stageId, booking.id),
      'Rezervace byla zrušena.',
    );
  }

  @override
  Widget build(BuildContext context) {
    final overview = ref.watch(interviewOverviewProvider(_key));
    final theme = Theme.of(context);

    return overview.when(
      loading: () => const Center(child: CircularProgressIndicator()),
      error: (e, _) =>
          ErrorView(error: e, onRetry: () => ref.invalidate(interviewOverviewProvider(_key))),
      data: (o) {
        final booking = o.activeBooking;
        return ListView(
          controller: widget.scrollController,
          padding: const EdgeInsets.fromLTRB(16, 0, 16, 24),
          children: [
            Text(widget.stage.name, style: theme.textTheme.titleLarge),
            const SizedBox(height: 16),
            if (booking != null) ...[
              Card(
                color: theme.colorScheme.primaryContainer,
                child: Padding(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(children: [
                        const Icon(Icons.event_available),
                        const SizedBox(width: 8),
                        Text('Máte rezervováno', style: theme.textTheme.titleMedium),
                      ]),
                      const SizedBox(height: 8),
                      Text(formatDateTime(booking.startsAt),
                          style: theme.textTheme.titleSmall),
                      Text('do ${formatTime(booking.endsAt)}'),
                      if (booking.location != null && booking.location!.isNotEmpty)
                        Text('Místo: ${booking.location}'),
                      if (booking.meetingUrl != null && booking.meetingUrl!.isNotEmpty)
                        SelectableText('Odkaz: ${booking.meetingUrl}'),
                      if (booking.canCancel) ...[
                        const SizedBox(height: 8),
                        OutlinedButton(
                          onPressed: _busy ? null : () => _cancel(booking),
                          child: const Text('Zrušit rezervaci'),
                        ),
                      ],
                    ],
                  ),
                ),
              ),
            ] else ...[
              Text('Vyberte si volný termín', style: theme.textTheme.titleMedium),
              const SizedBox(height: 8),
              if (o.slots.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 24),
                  child: Text(
                      'Momentálně nejsou k dispozici žádné volné termíny. Zkuste to později nebo napište HR přes chat.'),
                )
              else
                for (final slot in o.slots)
                  Card(
                    child: ListTile(
                      leading: const Icon(Icons.schedule),
                      title: Text(formatDateTime(slot.startsAt)),
                      subtitle: Text([
                        'do ${formatTime(slot.endsAt)}',
                        if (slot.location != null && slot.location!.isNotEmpty) slot.location!,
                        if (slot.meetingUrl != null && slot.meetingUrl!.isNotEmpty) 'online',
                      ].join(' • ')),
                      trailing: FilledButton(
                        onPressed: _busy ? null : () => _book(slot),
                        child: const Text('Rezervovat'),
                      ),
                    ),
                  ),
            ],
            if (o.bookings.any((b) => !b.isConfirmed)) ...[
              const SectionHeader('Historie rezervací'),
              for (final b in o.bookings.where((b) => !b.isConfirmed))
                ListTile(
                  dense: true,
                  contentPadding: EdgeInsets.zero,
                  leading: const Icon(Icons.history),
                  title: Text(formatDateTime(b.startsAt)),
                  subtitle: Text(switch (b.status) {
                    'cancelled' => 'Zrušeno',
                    'completed' => 'Proběhlo',
                    'no_show' => 'Neúčast',
                    _ => b.status,
                  }),
                ),
            ],
          ],
        );
      },
    );
  }
}
