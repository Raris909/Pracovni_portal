import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../../auth/presentation/auth_controller.dart';
import '../data/profile_repository.dart';
import '../domain/candidate_profile_model.dart';
import 'profile_entry_sheets.dart';
import '../../notifications/presentation/notifications_screen.dart';

class ProfileScreen extends ConsumerWidget {
  const ProfileScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final profileAsync = ref.watch(profileProvider);
    final documents = ref.watch(documentsProvider(0)).valueOrNull?.items ?? const <CandidateDocument>[];

    return Scaffold(
      appBar: AppBar(
        title: const Text('Můj profil'),
        actions: [
          const NotificationBell(),
          IconButton(
            tooltip: 'Upravit profil',
            icon: const Icon(Icons.edit_outlined),
            onPressed: profileAsync.hasValue ? () => context.push('/profile/edit') : null,
          ),
          IconButton(
            tooltip: 'Účet a heslo',
            icon: const Icon(Icons.manage_accounts_outlined),
            onPressed: () => context.push('/profile/account'),
          ),
          IconButton(
            tooltip: 'Odhlásit se',
            icon: const Icon(Icons.logout),
            onPressed: () => _confirmLogout(context, ref),
          ),
        ],
      ),
      body: profileAsync.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(profileProvider)),
        data: (profile) {
          CandidateDocument? currentCv;
          for (final d in documents) {
            if (d.id == profile.currentCvId) currentCv = d;
          }
          return RefreshIndicator(
            onRefresh: () async {
              ref.invalidate(documentsProvider);
              ref.invalidate(profileProvider);
              await ref.read(profileProvider.future);
            },
            child: ListView(
              padding: const EdgeInsets.all(16),
              children: [
                _Header(profile: profile),
                const SizedBox(height: 16),
                _CvCard(currentCv: currentCv, hasCv: profile.currentCvId != null),
                const SizedBox(height: 8),
                FilledButton.tonalIcon(
                  icon: const Icon(Icons.auto_awesome),
                  label: const Text('AI hodnocení mého CV'),
                  onPressed: () => context.push('/profile/cv-review'),
                ),
                if (profile.summary != null && profile.summary!.isNotEmpty) ...[
                  const SectionHeader('O mně'),
                  Text(profile.summary!),
                ],
                const SectionHeader('Dovednosti'),
                profile.skills.isEmpty
                    ? const Text('Zatím nejsou uvedeny žádné dovednosti.')
                    : Wrap(
                        spacing: 8,
                        runSpacing: 4,
                        children: [for (final s in profile.skills) Chip(label: Text(s))],
                      ),
                SectionHeader(
                  'Pracovní zkušenosti',
                  trailing: IconButton(
                    tooltip: 'Přidat zkušenost',
                    icon: const Icon(Icons.add_circle_outline),
                    onPressed: () => showExperienceSheet(context, ref),
                  ),
                ),
                if (profile.experiences.isEmpty) const Text('Zatím žádné záznamy.'),
                for (final e in profile.experiences) _ExperienceTile(experience: e),
                SectionHeader(
                  'Vzdělání',
                  trailing: IconButton(
                    tooltip: 'Přidat vzdělání',
                    icon: const Icon(Icons.add_circle_outline),
                    onPressed: () => showEducationSheet(context, ref),
                  ),
                ),
                if (profile.education.isEmpty) const Text('Zatím žádné záznamy.'),
                for (final e in profile.education) _EducationTile(education: e),
                const SizedBox(height: 24),
              ],
            ),
          );
        },
      ),
    );
  }

  Future<void> _confirmLogout(BuildContext context, WidgetRef ref) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Odhlásit se?'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Zrušit')),
          FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Odhlásit')),
        ],
      ),
    );
    if (ok == true) await ref.read(authControllerProvider.notifier).logout();
  }
}

class _Header extends StatelessWidget {
  const _Header({required this.profile});

  final CandidateProfile profile;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final subtitle = [
      if (profile.headline != null && profile.headline!.isNotEmpty) profile.headline!,
      if (profile.location != null) profile.location!,
    ].join(' • ');
    return Container(
      padding: const EdgeInsets.all(18),
      decoration: BoxDecoration(
        color: theme.colorScheme.primaryContainer.withValues(alpha: 0.55),
        borderRadius: BorderRadius.circular(22),
      ),
      child: Row(
      children: [
        CircleAvatar(
          radius: 34,
          backgroundColor: theme.colorScheme.primary,
          foregroundColor: theme.colorScheme.onPrimary,
          child: Text(profile.initials,
              style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w700)),
        ),
        const SizedBox(width: 16),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(profile.fullName,
                  style: theme.textTheme.titleLarge?.copyWith(fontWeight: FontWeight.bold)),
              if (subtitle.isNotEmpty) Text(subtitle),
              const SizedBox(height: 4),
              Text(profile.email, style: theme.textTheme.bodySmall),
              if (profile.phone != null && profile.phone!.isNotEmpty)
                Text(profile.phone!, style: theme.textTheme.bodySmall),
            ],
          ),
        ),
      ],
    ),
    );
  }
}

class _CvCard extends StatelessWidget {
  const _CvCard({required this.currentCv, required this.hasCv});

  final CandidateDocument? currentCv;
  final bool hasCv;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: ListTile(
        leading: const Icon(Icons.description_outlined, size: 32),
        title: Text(currentCv != null
            ? currentCv!.originalFilename
            : hasCv
                ? 'Aktuální CV nahráno'
                : 'Zatím nemáte nahrané CV'),
        subtitle: Text(currentCv != null
            ? 'Nahráno ${formatDate(currentCv!.createdAt)} • ${formatFileSize(currentCv!.sizeBytes)}'
            : 'Nahrajte CV ve formátu PDF nebo DOCX.'),
        trailing: const Icon(Icons.chevron_right),
        onTap: () => context.push('/profile/cv'),
      ),
    );
  }
}

class _ExperienceTile extends ConsumerWidget {
  const _ExperienceTile({required this.experience});

  final CandidateExperience experience;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Card(
      child: ListTile(
        title: Text(experience.position),
        subtitle: Text([
          '${experience.employer} • ${formatRange(experience.startDate, experience.endDate)}',
          if (experience.description != null && experience.description!.isNotEmpty)
            experience.description!,
        ].join('\n')),
        isThreeLine: experience.description != null && experience.description!.isNotEmpty,
        trailing: _EntryMenu(
          onEdit: () => showExperienceSheet(context, ref, existing: experience),
          onDelete: () => _delete(context, ref),
        ),
      ),
    );
  }

  Future<void> _delete(BuildContext context, WidgetRef ref) async {
    if (!await confirmDelete(context, 'Smazat zkušenost?')) return;
    try {
      await ref.read(profileRepositoryProvider).deleteExperience(experience.id);
      ref.invalidate(profileProvider);
    } catch (e) {
      if (context.mounted) showSnack(context, errorText(e), error: true);
    }
  }
}

class _EducationTile extends ConsumerWidget {
  const _EducationTile({required this.education});

  final CandidateEducation education;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final title = [education.degree, education.fieldOfStudy]
        .where((e) => e != null && e.isNotEmpty)
        .join(' – ');
    return Card(
      child: ListTile(
        title: Text(education.school),
        subtitle: Text([
          if (title.isNotEmpty) title,
          formatRange(education.startDate, education.endDate),
        ].join('\n')),
        isThreeLine: title.isNotEmpty,
        trailing: _EntryMenu(
          onEdit: () => showEducationSheet(context, ref, existing: education),
          onDelete: () => _delete(context, ref),
        ),
      ),
    );
  }

  Future<void> _delete(BuildContext context, WidgetRef ref) async {
    if (!await confirmDelete(context, 'Smazat vzdělání?')) return;
    try {
      await ref.read(profileRepositoryProvider).deleteEducation(education.id);
      ref.invalidate(profileProvider);
    } catch (e) {
      if (context.mounted) showSnack(context, errorText(e), error: true);
    }
  }
}

class _EntryMenu extends StatelessWidget {
  const _EntryMenu({required this.onEdit, required this.onDelete});

  final VoidCallback onEdit;
  final VoidCallback onDelete;

  @override
  Widget build(BuildContext context) {
    return PopupMenuButton<String>(
      onSelected: (v) => v == 'edit' ? onEdit() : onDelete(),
      itemBuilder: (_) => const [
        PopupMenuItem(value: 'edit', child: Text('Upravit')),
        PopupMenuItem(value: 'delete', child: Text('Smazat')),
      ],
    );
  }
}

Future<bool> confirmDelete(BuildContext context, String title) async {
  final ok = await showDialog<bool>(
    context: context,
    builder: (ctx) => AlertDialog(
      title: Text(title),
      actions: [
        TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Zrušit')),
        FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Smazat')),
      ],
    ),
  );
  return ok == true;
}
