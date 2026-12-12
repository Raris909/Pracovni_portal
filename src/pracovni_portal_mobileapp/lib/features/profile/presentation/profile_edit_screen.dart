import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/validators.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/profile_repository.dart';
import '../domain/candidate_profile_model.dart';

class ProfileEditScreen extends ConsumerWidget {
  const ProfileEditScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final profile = ref.watch(profileProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Upravit profil')),
      body: profile.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(profileProvider)),
        data: (p) => _ProfileForm(profile: p),
      ),
    );
  }
}

class _ProfileForm extends ConsumerStatefulWidget {
  const _ProfileForm({required this.profile});

  final CandidateProfile profile;

  @override
  ConsumerState<_ProfileForm> createState() => _ProfileFormState();
}

class _ProfileFormState extends ConsumerState<_ProfileForm> {
  static const _maxSkills = 50;

  final _formKey = GlobalKey<FormState>();
  late final _firstName = TextEditingController(text: widget.profile.firstName);
  late final _lastName = TextEditingController(text: widget.profile.lastName);
  late final _phone = TextEditingController(text: widget.profile.phone);
  late final _headline = TextEditingController(text: widget.profile.headline);
  late final _city = TextEditingController(text: widget.profile.city);
  late final _country = TextEditingController(text: widget.profile.countryCode);
  late final _summary = TextEditingController(text: widget.profile.summary);
  final _skillInput = TextEditingController();
  late final List<String> _skills = [...widget.profile.skills];
  String? _skillError;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    for (final c in [_firstName, _lastName, _phone, _headline, _city, _country, _summary, _skillInput]) {
      c.dispose();
    }
    super.dispose();
  }

  void _addSkill() {
    final value = _skillInput.text.trim();
    if (value.isEmpty) return;
    String? error;
    if (value.length > 100) {
      error = 'Dovednost může mít nejvýše 100 znaků.';
    } else if (_skills.any((s) => s.toLowerCase() == value.toLowerCase())) {
      error = 'Dovednost už je v seznamu.';
    } else if (_skills.length >= _maxSkills) {
      error = 'Maximálně $_maxSkills dovedností.';
    }
    setState(() {
      _skillError = error;
      if (error == null) {
        _skills.add(value);
        _skillInput.clear();
      }
    });
  }

  Future<void> _save() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(profileRepositoryProvider).updateProfile(
            firstName: _firstName.text,
            lastName: _lastName.text,
            phone: _phone.text,
            headline: _headline.text,
            summary: _summary.text,
            city: _city.text,
            countryCode: _country.text.trim().toUpperCase(),
            skills: _skills,
          );
      ref.invalidate(profileProvider);
      if (mounted) {
        showSnack(context, 'Profil byl uložen.');
        context.pop();
      }
    } catch (e) {
      if (mounted) setState(() => _error = errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Form(
      key: _formKey,
      child: ListView(
        padding: const EdgeInsets.all(16),
        children: [
          TextFormField(
            controller: _firstName,
            textCapitalization: TextCapitalization.words,
            decoration: const InputDecoration(labelText: 'Jméno *'),
            validator: (v) => Validators.required(v, maxLength: 100, label: 'Jméno'),
          ),
          const SizedBox(height: 12),
          TextFormField(
            controller: _lastName,
            textCapitalization: TextCapitalization.words,
            decoration: const InputDecoration(labelText: 'Příjmení *'),
            validator: (v) => Validators.required(v, maxLength: 100, label: 'Příjmení'),
          ),
          const SizedBox(height: 12),
          TextFormField(
            controller: _headline,
            decoration: const InputDecoration(
                labelText: 'Profesní titul', hintText: 'např. Flutter vývojář'),
            validator: (v) => Validators.optional(v, maxLength: 200, label: 'Titul'),
          ),
          const SizedBox(height: 12),
          TextFormField(
            controller: _phone,
            keyboardType: TextInputType.phone,
            maxLength: 30,
            inputFormatters: [FilteringTextInputFormatter.allow(RegExp(r'[0-9+\-\s()]'))],
            decoration: const InputDecoration(
              labelText: 'Telefon',
              hintText: '+420 777 123 456',
              counterText: '',
            ),
            validator: Validators.phone,
          ),
          const SizedBox(height: 12),
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(
                flex: 3,
                child: TextFormField(
                  controller: _city,
                  decoration: const InputDecoration(labelText: 'Město'),
                  validator: (v) => Validators.optional(v, maxLength: 200, label: 'Město'),
                ),
              ),
              const SizedBox(width: 12),
              Expanded(
                flex: 2,
                child: TextFormField(
                  controller: _country,
                  textCapitalization: TextCapitalization.characters,
                  decoration: const InputDecoration(labelText: 'Země', hintText: 'CZ'),
                  validator: (v) => Validators.countryCode(v?.toUpperCase()),
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          TextFormField(
            controller: _summary,
            maxLines: 5,
            decoration: const InputDecoration(labelText: 'O mně', alignLabelWithHint: true),
            validator: (v) => Validators.optional(v, maxLength: 10000, label: 'Text'),
          ),
          const SectionHeader('Dovednosti'),
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(
                child: TextField(
                  controller: _skillInput,
                  textInputAction: TextInputAction.done,
                  onSubmitted: (_) => _addSkill(),
                  decoration: InputDecoration(
                      labelText: 'Přidat dovednost', errorText: _skillError),
                ),
              ),
              const SizedBox(width: 8),
              Padding(
                padding: const EdgeInsets.only(top: 4),
                child: IconButton.filledTonal(
                  onPressed: _addSkill,
                  icon: const Icon(Icons.add),
                  tooltip: 'Přidat',
                ),
              ),
            ],
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 8,
            runSpacing: 4,
            children: [
              for (final s in _skills)
                InputChip(label: Text(s), onDeleted: () => setState(() => _skills.remove(s))),
            ],
          ),
          if (_error != null) ...[
            const SizedBox(height: 16),
            Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
          ],
          const SizedBox(height: 24),
          FilledButton(
            onPressed: _busy ? null : _save,
            child: _busy
                ? const SizedBox(
                    height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                : const Text('Uložit změny'),
          ),
        ],
      ),
    );
  }
}
