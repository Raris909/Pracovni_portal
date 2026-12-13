import 'package:flutter/material.dart';
import '../../../shared/widgets/page_controls.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../../applications/data/application_repository.dart';
import '../../chat/data/chat_repository.dart';
import '../../profile/data/profile_repository.dart';
import '../../profile/domain/candidate_profile_model.dart';
import '../domain/job_offer_model.dart';
import 'jobs_feed_controller.dart';

class JobDetailScreen extends ConsumerWidget {
  const JobDetailScreen({super.key, required this.jobId});

  final String jobId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final jobAsync = ref.watch(jobDetailProvider(jobId));
    final existing = ref.watch(jobApplicationProvider(jobId)).valueOrNull;

    return Scaffold(
      appBar: AppBar(title: const Text('Detail pozice')),
      body: jobAsync.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(jobDetailProvider(jobId))),
        data: (job) => _JobBody(job: job),
      ),
      bottomNavigationBar: jobAsync.hasValue
          ? SafeArea(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: existing != null
                    ? OutlinedButton.icon(
                        icon: const Icon(Icons.assignment_turned_in_outlined),
                        label: const Text('Již přihlášeno – zobrazit přihlášku'),
                        onPressed: () => context.go('/applications/${existing.id}'),
                      )
                    : FilledButton.icon(
                        icon: const Icon(Icons.send),
                        label: const Text('Odpovědět na nabídku'),
                        onPressed: () => _showApplySheet(context, jobAsync.requireValue),
                      ),
              ),
            )
          : null,
    );
  }

  void _showApplySheet(BuildContext context, JobOfferDetail job) {
    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (_) => _ApplySheet(job: job, parentContext: context),
    );
  }
}

class _JobBody extends StatelessWidget {
  const _JobBody({required this.job});

  final JobOfferDetail job;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text(job.title, style: theme.textTheme.headlineSmall),
        const SizedBox(height: 4),
        Text(job.company.name, style: theme.textTheme.titleMedium),
        const SizedBox(height: 12),
        Wrap(
          spacing: 8,
          runSpacing: 4,
          children: [
            if (job.location != null && job.location!.isNotEmpty)
              Chip(avatar: const Icon(Icons.place_outlined, size: 18), label: Text(job.location!)),
            Chip(label: Text(job.workMode.label)),
            Chip(label: Text(job.employmentType.label)),
            Chip(
                avatar: const Icon(Icons.payments_outlined, size: 18),
                label: Text(job.formattedSalary)),
          ],
        ),
        if (job.applicationDeadline != null) ...[
          const SizedBox(height: 8),
          Text('Přihlášky do ${formatDate(job.applicationDeadline!)}',
              style: theme.textTheme.bodySmall),
        ],
        const SectionHeader('Popis pozice'),
        Text(job.description),
        if (job.requirements.trim().isNotEmpty) ...[
          const SectionHeader('Požadavky'),
          Text(job.requirements),
        ],
        const SectionHeader('O firmě'),
        if (job.company.description != null && job.company.description!.isNotEmpty)
          Text(job.company.description!),
        if (job.company.address != null && job.company.address!.isNotEmpty)
          Padding(
            padding: const EdgeInsets.only(top: 8),
            child: Row(children: [
              const Icon(Icons.business_outlined, size: 18),
              const SizedBox(width: 6),
              Expanded(child: Text(job.company.address!)),
            ]),
          ),
        if (job.company.websiteUrl != null && job.company.websiteUrl!.isNotEmpty)
          Padding(
            padding: const EdgeInsets.only(top: 4),
            child: Row(children: [
              const Icon(Icons.language, size: 18),
              const SizedBox(width: 6),
              Expanded(child: SelectableText(job.company.websiteUrl!)),
            ]),
          ),
        const SizedBox(height: 24),
      ],
    );
  }
}

class _ApplySheet extends ConsumerStatefulWidget {
  const _ApplySheet({required this.job, required this.parentContext});

  final JobOfferDetail job;
  final BuildContext parentContext;

  @override
  ConsumerState<_ApplySheet> createState() => _ApplySheetState();
}

class _ApplySheetState extends ConsumerState<_ApplySheet> {
  final _message = TextEditingController();
  final Set<String> _selected = {};
  int _documentOffset = 0;
  bool _selectionInitialised = false;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _message.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    final cvs = (ref.read(documentsProvider(0)).valueOrNull?.items ?? const <CandidateDocument>[])
        .where((d) => d.isCv)
        .toList();
    if (cvs.isEmpty || (_selected.isEmpty && !cvs.any((d) => d.isCurrentCv))) {
      setState(() => _error = 'Pro odeslání přihlášky nahrajte životopis.');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final id = await ref.read(applicationRepositoryProvider).submitApplication(
            jobOfferId: widget.job.id,
            coverMessage: _message.text,
            documentIds: _selected.toList(),
          );
      ref
        ..invalidate(myApplicationsProvider)
        ..invalidate(jobApplicationProvider(widget.job.id))
        ..invalidate(conversationsProvider);
      if (!mounted) return;
      Navigator.pop(context);
      if (widget.parentContext.mounted) {
        showSnack(widget.parentContext, 'Přihláška byla odeslána.');
        widget.parentContext.go('/applications/$id');
      }
    } on ApiException catch (e) {
      setState(() => _error = switch (e.statusCode) {
            409 => 'Na tuto nabídku jste se již přihlásili.',
            404 => 'Nabídka už není otevřená pro přihlášky.',
            _ => e.message,
          });
      if (e.isConflict) {
        ref.invalidate(myApplicationsProvider);
        ref.invalidate(jobApplicationProvider(widget.job.id));
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final firstPage = ref.watch(documentsProvider(0));
    final docs = ref.watch(documentsProvider(_documentOffset));

    // Pre-select the current CV once documents are loaded.
    firstPage.whenData((page) {
      if (!_selectionInitialised) {
        _selectionInitialised = true;
        _selected.addAll(page.items.where((d) => d.isCurrentCv).map((d) => d.id));
      }
    });

    final cvList = (firstPage.valueOrNull?.items ?? const <CandidateDocument>[]).where((d) => d.isCv).toList();
    final canApply = cvList.isNotEmpty && (_selected.isNotEmpty || cvList.any((d) => d.isCurrentCv));

    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.of(context).viewInsets.bottom),
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Přihláška na pozici', style: theme.textTheme.titleLarge),
            Text(widget.job.title, style: theme.textTheme.bodyMedium),
            const SizedBox(height: 16),
            TextField(
              controller: _message,
              maxLines: 4,
              maxLength: 5000,
              decoration: const InputDecoration(
                labelText: 'Průvodní zpráva (nepovinné)',
                alignLabelWithHint: true,
              ),
            ),
            const SizedBox(height: 12),
            Text('Přiložené dokumenty', style: theme.textTheme.titleSmall),
            docs.when(
              loading: () => const Padding(
                  padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator())),
              error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(documentsProvider)),
              data: (page) => cvList.isEmpty
                  ? _NoCvNotice(onUpload: () {
                      Navigator.pop(context);
                      widget.parentContext.go('/profile/cv');
                    })
                  : Column(children: [
                      for (final d in page.items)
                        CheckboxListTile(
                          contentPadding: EdgeInsets.zero,
                          value: _selected.contains(d.id),
                          onChanged: (v) => setState(
                              () => v == true ? _selected.add(d.id) : _selected.remove(d.id)),
                          title: Text(d.originalFilename),
                          subtitle: Text(
                              '${d.isCurrentCv ? 'Aktuální CV • ' : ''}${formatDate(d.createdAt)}'),
                        ),
                      if (_documentOffset > 0 || page.hasNext)
                        Text('Vybrané dokumenty: ${_selected.length}'),
                      PageControls(offset: _documentOffset, hasNext: page.hasNext,
                          onChanged: (value) => setState(() => _documentOffset = value)),
                    ]),
            ),
            const SizedBox(height: 4),
            Text(
              'Firma uvidí snímek vašeho profilu (údaje, praxi, vzdělání) a vybrané dokumenty. '
              'Pokud nevyberete nic, přiloží se aktuální CV z profilu.',
              style: theme.textTheme.bodySmall,
            ),
            if (_error != null) ...[
              const SizedBox(height: 12),
              Text(_error!, style: TextStyle(color: theme.colorScheme.error)),
            ],
            const SizedBox(height: 16),
            FilledButton(
              onPressed: (_busy || !canApply) ? null : _submit,
              child: _busy
                  ? const SizedBox(
                      height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                  : const Text('Odeslat přihlášku'),
            ),
          ],
        ),
      ),
    );
  }
}

/// Shown instead of the document list when the candidate has not uploaded any CV yet.
class _NoCvNotice extends StatelessWidget {
  const _NoCvNotice({required this.onUpload});

  final VoidCallback onUpload;

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Container(
      margin: const EdgeInsets.symmetric(vertical: 8),
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: scheme.errorContainer,
        borderRadius: BorderRadius.circular(14),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text('Nemáte nahraný životopis',
              style: TextStyle(fontWeight: FontWeight.w700, color: scheme.onErrorContainer)),
          const SizedBox(height: 4),
          Text('Přihlášku nelze odeslat bez životopisu. Nahrajte ho v profilu (PDF nebo DOCX).',
              style: TextStyle(color: scheme.onErrorContainer)),
          const SizedBox(height: 8),
          FilledButton.tonalIcon(
            onPressed: onUpload,
            icon: const Icon(Icons.upload_file),
            label: const Text('Nahrát životopis'),
          ),
        ],
      ),
    );
  }
}
