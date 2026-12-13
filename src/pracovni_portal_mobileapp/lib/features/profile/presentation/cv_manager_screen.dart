import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import '../../../shared/widgets/page_controls.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/profile_repository.dart';
import '../domain/candidate_profile_model.dart';

class CvManagerScreen extends ConsumerStatefulWidget {
  const CvManagerScreen({super.key});

  @override
  ConsumerState<CvManagerScreen> createState() => _CvManagerScreenState();
}

class _CvManagerScreenState extends ConsumerState<CvManagerScreen> {
  static const _maxBytes = 10 * 1024 * 1024; // matches [RequestSizeLimit] on the API

  int _offset = 0;
  bool _uploading = false;

  Future<void> _upload() async {
    final result = await FilePicker.platform.pickFiles(
      type: FileType.custom,
      allowedExtensions: const ['pdf', 'docx'],
      withData: false,
    );
    final picked = result?.files.single;
    if (picked == null) return;

    if (picked.size > _maxBytes) {
      if (mounted) showSnack(context, 'Soubor je příliš velký (maximum je 10 MB).', error: true);
      return;
    }
    if (picked.path == null && picked.bytes == null) {
      if (mounted) showSnack(context, 'Soubor se nepodařilo načíst.', error: true);
      return;
    }

    setState(() => _uploading = true);
    try {
      await ref.read(profileRepositoryProvider).uploadCv(
            filename: picked.name,
            path: picked.path,
            bytes: picked.bytes,
          );
      if (mounted) setState(() => _offset = 0);
      ref
        ..invalidate(documentsProvider)
        ..invalidate(profileProvider);
      if (mounted) showSnack(context, 'CV bylo nahráno a nastaveno jako aktuální.');
    } catch (e) {
      if (mounted) showSnack(context, errorText(e), error: true);
    } finally {
      if (mounted) setState(() => _uploading = false);
    }
  }

  Future<void> _setCurrent(CandidateDocument doc) async {
    try {
      await ref.read(profileRepositoryProvider).setCurrentCv(doc.id);
      if (mounted) setState(() => _offset = 0);
      ref
        ..invalidate(documentsProvider)
        ..invalidate(profileProvider);
      if (mounted) showSnack(context, 'Aktuální CV bylo změněno.');
    } catch (e) {
      if (mounted) showSnack(context, errorText(e), error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final docs = ref.watch(documentsProvider(_offset));
    return Scaffold(
      appBar: AppBar(title: const Text('Moje CV')),
      floatingActionButton: FloatingActionButton.extended(
        onPressed: _uploading ? null : _upload,
        icon: _uploading
            ? const SizedBox(width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
            : const Icon(Icons.upload_file),
        label: Text(_uploading ? 'Nahrávám…' : 'Nahrát CV'),
      ),
      bottomNavigationBar: docs.valueOrNull == null ? null : SafeArea(
        child: PageControls(offset: _offset, hasNext: docs.requireValue.hasNext,
            onChanged: (value) => setState(() => _offset = value))),
      body: docs.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(documentsProvider)),
        data: (page) {
          final cvs = page.items.where((d) => d.isCv).toList();
          if (cvs.isEmpty) {
            return const EmptyView(
              icon: Icons.description_outlined,
              title: 'Zatím jste nenahráli žádné CV',
              message: 'Nahrajte životopis ve formátu PDF nebo DOCX (max. 10 MB).',
            );
          }
          return RefreshIndicator(
            onRefresh: () async {
              ref.invalidate(documentsProvider);
              await ref.read(documentsProvider(_offset).future);
            },
            child: ListView.separated(
              padding: const EdgeInsets.fromLTRB(16, 16, 16, 96),
              itemCount: cvs.length,
              separatorBuilder: (_, __) => const SizedBox(height: 8),
              itemBuilder: (context, i) {
                final doc = cvs[i];
                return Card(
                  child: ListTile(
                    leading: Icon(
                      doc.mimeType == 'application/pdf'
                          ? Icons.picture_as_pdf_outlined
                          : Icons.description_outlined,
                      size: 32,
                    ),
                    title: Text(doc.originalFilename, maxLines: 2, overflow: TextOverflow.ellipsis),
                    subtitle: Text(
                        '${formatDate(doc.createdAt)} • ${formatFileSize(doc.sizeBytes)}${doc.isCurrentCv ? '\nAktuální CV' : ''}'),
                    isThreeLine: doc.isCurrentCv,
                    trailing: PopupMenuButton<String>(
                      onSelected: (v) {
                        if (v == 'current') _setCurrent(doc);
                        if (v == 'review') context.push('/profile/cv-review?documentId=${doc.id}');
                      },
                      itemBuilder: (_) => [
                        if (!doc.isCurrentCv)
                          const PopupMenuItem(value: 'current', child: Text('Nastavit jako aktuální')),
                        const PopupMenuItem(value: 'review', child: Text('AI hodnocení')),
                      ],
                    ),
                  ),
                );
              },
            ),
          );
        },
      ),
    );
  }
}
