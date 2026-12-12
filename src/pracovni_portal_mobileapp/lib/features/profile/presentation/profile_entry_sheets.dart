import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/utils/validators.dart';
import '../../../shared/widgets/date_field.dart';
import '../data/profile_repository.dart';
import '../domain/candidate_profile_model.dart';

Future<void> showExperienceSheet(BuildContext context, WidgetRef ref,
    {CandidateExperience? existing}) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => _ExperienceForm(existing: existing),
  );
}

Future<void> showEducationSheet(BuildContext context, WidgetRef ref,
    {CandidateEducation? existing}) {
  return showModalBottomSheet<void>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (_) => _EducationForm(existing: existing),
  );
}

String? _dateRangeError(DateTime? start, DateTime? end, {required bool submitted}) {
  if (end != null && start != null && end.isBefore(start)) {
    return 'Konec nesmí být před začátkem.';
  }
  return null;
}

class _SheetScaffold extends StatelessWidget {
  const _SheetScaffold({
    required this.title,
    required this.formKey,
    required this.children,
    required this.busy,
    required this.error,
    required this.onSave,
  });

  final String title;
  final GlobalKey<FormState> formKey;
  final List<Widget> children;
  final bool busy;
  final String? error;
  final VoidCallback onSave;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.of(context).viewInsets.bottom),
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Form(
          key: formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(title, style: Theme.of(context).textTheme.titleLarge),
              const SizedBox(height: 16),
              ...children,
              if (error != null) ...[
                const SizedBox(height: 12),
                Text(error!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
              ],
              const SizedBox(height: 16),
              FilledButton(
                onPressed: busy ? null : onSave,
                child: busy
                    ? const SizedBox(
                        height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2))
                    : const Text('Uložit'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _ExperienceForm extends ConsumerStatefulWidget {
  const _ExperienceForm({this.existing});

  final CandidateExperience? existing;

  @override
  ConsumerState<_ExperienceForm> createState() => _ExperienceFormState();
}

class _ExperienceFormState extends ConsumerState<_ExperienceForm> {
  final _formKey = GlobalKey<FormState>();
  late final _employer = TextEditingController(text: widget.existing?.employer);
  late final _position = TextEditingController(text: widget.existing?.position);
  late final _description = TextEditingController(text: widget.existing?.description);
  late DateTime? _start = widget.existing?.startDate;
  late DateTime? _end = widget.existing?.endDate;
  bool _startMissing = false;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _employer.dispose();
    _position.dispose();
    _description.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final valid = _formKey.currentState!.validate();
    setState(() => _startMissing = _start == null);
    if (!valid ||
        _start == null ||
        _start!.isAfter(DateTime.now()) ||
        _dateRangeError(_start, _end, submitted: true) != null) {
      setState(() {});
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(profileRepositoryProvider).saveExperience(
            id: widget.existing?.id,
            employer: _employer.text,
            position: _position.text,
            description: _description.text,
            startDate: _start!,
            endDate: _end,
          );
      ref.invalidate(profileProvider);
      if (mounted) Navigator.pop(context);
    } catch (e) {
      if (mounted) setState(() => _error = errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return _SheetScaffold(
      title: widget.existing == null ? 'Nová pracovní zkušenost' : 'Upravit zkušenost',
      formKey: _formKey,
      busy: _busy,
      error: _error,
      onSave: _save,
      children: [
        TextFormField(
          controller: _position,
          decoration: const InputDecoration(labelText: 'Pozice *'),
          validator: (v) => Validators.required(v, maxLength: 200, label: 'Pozice'),
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _employer,
          decoration: const InputDecoration(labelText: 'Zaměstnavatel *'),
          validator: (v) => Validators.required(v, maxLength: 200, label: 'Zaměstnavatel'),
        ),
        const SizedBox(height: 12),
        DateField(
          label: 'Od',
          isRequired: true,
          value: _start,
          errorText: _startMissing
              ? 'Datum začátku je povinné.'
              : (_start != null && _start!.isAfter(DateTime.now())
                  ? 'Začátek zaměstnání nesmí být v budoucnu.'
                  : null),
          onChanged: (d) => setState(() {
            _start = d;
            _startMissing = false;
          }),
        ),
        const SizedBox(height: 12),
        DateField(
          label: 'Do (prázdné = současnost)',
          value: _end,
          errorText: _dateRangeError(_start, _end, submitted: true),
          onChanged: (d) => setState(() => _end = d),
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _description,
          maxLines: 4,
          decoration: const InputDecoration(labelText: 'Popis'),
          validator: (v) => Validators.optional(v, maxLength: 10000, label: 'Popis'),
        ),
      ],
    );
  }
}

class _EducationForm extends ConsumerStatefulWidget {
  const _EducationForm({this.existing});

  final CandidateEducation? existing;

  @override
  ConsumerState<_EducationForm> createState() => _EducationFormState();
}

class _EducationFormState extends ConsumerState<_EducationForm> {
  final _formKey = GlobalKey<FormState>();
  late final _school = TextEditingController(text: widget.existing?.school);
  late final _field = TextEditingController(text: widget.existing?.fieldOfStudy);
  late final _degree = TextEditingController(text: widget.existing?.degree);
  late DateTime? _start = widget.existing?.startDate;
  late DateTime? _end = widget.existing?.endDate;
  bool _startMissing = false;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _school.dispose();
    _field.dispose();
    _degree.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final valid = _formKey.currentState!.validate();
    setState(() => _startMissing = _start == null);
    if (!valid || _start == null || _dateRangeError(_start, _end, submitted: true) != null) {
      setState(() {});
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(profileRepositoryProvider).saveEducation(
            id: widget.existing?.id,
            school: _school.text,
            fieldOfStudy: _field.text,
            degree: _degree.text,
            startDate: _start!,
            endDate: _end,
          );
      ref.invalidate(profileProvider);
      if (mounted) Navigator.pop(context);
    } catch (e) {
      if (mounted) setState(() => _error = errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return _SheetScaffold(
      title: widget.existing == null ? 'Nové vzdělání' : 'Upravit vzdělání',
      formKey: _formKey,
      busy: _busy,
      error: _error,
      onSave: _save,
      children: [
        TextFormField(
          controller: _school,
          decoration: const InputDecoration(labelText: 'Škola *'),
          validator: (v) => Validators.required(v, maxLength: 200, label: 'Škola'),
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _field,
          decoration: const InputDecoration(labelText: 'Obor'),
          validator: (v) => Validators.optional(v, maxLength: 200, label: 'Obor'),
        ),
        const SizedBox(height: 12),
        TextFormField(
          controller: _degree,
          decoration: const InputDecoration(labelText: 'Titul / stupeň (např. Bc.)'),
          validator: (v) => Validators.optional(v, maxLength: 100, label: 'Titul'),
        ),
        const SizedBox(height: 12),
        DateField(
          label: 'Od',
          isRequired: true,
          value: _start,
          errorText: _startMissing ? 'Datum začátku je povinné.' : null,
          onChanged: (d) => setState(() {
            _start = d;
            _startMissing = false;
          }),
        ),
        const SizedBox(height: 12),
        DateField(
          label: 'Do (prázdné = probíhá)',
          value: _end,
          errorText: _dateRangeError(_start, _end, submitted: true),
          onChanged: (d) => setState(() => _end = d),
        ),
      ],
    );
  }
}
