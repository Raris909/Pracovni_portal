enum WorkMode {
  onsite('onsite', 'Na místě'),
  hybrid('hybrid', 'Hybridně'),
  remote('remote', 'Na dálku');

  const WorkMode(this.apiValue, this.label);
  final String apiValue;
  final String label;

  static WorkMode parse(String? value) =>
      WorkMode.values.firstWhere((e) => e.apiValue == value, orElse: () => WorkMode.onsite);
}

enum EmploymentType {
  fullTime('full_time', 'Plný úvazek'),
  partTime('part_time', 'Částečný úvazek'),
  contract('contract', 'Kontrakt'),
  internship('internship', 'Stáž');

  const EmploymentType(this.apiValue, this.label);
  final String apiValue;
  final String label;

  static EmploymentType parse(String? value) => EmploymentType.values
      .firstWhere((e) => e.apiValue == value, orElse: () => EmploymentType.fullTime);
}

enum SalaryPeriod {
  hour('hour', 'hod.'),
  month('month', 'měs.'),
  year('year', 'rok');

  const SalaryPeriod(this.apiValue, this.label);
  final String apiValue;
  final String label;

  static SalaryPeriod? parse(String? value) {
    for (final e in SalaryPeriod.values) {
      if (e.apiValue == value) return e;
    }
    return null;
  }
}

/// Item of `GET /api/jobs` (`JobOfferResponse`).
class JobOfferSummary {
  const JobOfferSummary({
    required this.id,
    required this.title,
    required this.companyName,
    required this.workMode,
    this.location,
  });

  final String id;
  final String title;
  final String companyName;
  final String? location;
  final WorkMode workMode;

  factory JobOfferSummary.fromJson(Map<String, dynamic> json) => JobOfferSummary(
        id: json['id'] as String,
        title: json['title'] as String,
        companyName: json['companyName'] as String,
        location: json['location'] as String?,
        workMode: WorkMode.parse(json['workMode'] as String?),
      );
}

class JobCompany {
  const JobCompany({
    required this.id,
    required this.name,
    this.description,
    this.websiteUrl,
    this.address,
  });

  final String id;
  final String name;
  final String? description;
  final String? websiteUrl;
  final String? address;

  factory JobCompany.fromJson(Map<String, dynamic> json) => JobCompany(
        id: json['id'] as String,
        name: json['name'] as String,
        description: json['description'] as String?,
        websiteUrl: json['websiteUrl'] as String?,
        address: json['address'] as String?,
      );
}

/// `GET /api/jobs/{id}` (`JobOfferDetailResponse`).
class JobOfferDetail {
  const JobOfferDetail({
    required this.id,
    required this.company,
    required this.title,
    required this.description,
    required this.requirements,
    required this.workMode,
    required this.employmentType,
    this.location,
    this.salaryMin,
    this.salaryMax,
    this.salaryCurrency,
    this.salaryPeriod,
    this.publishedAt,
    this.applicationDeadline,
  });

  final String id;
  final JobCompany company;
  final String title;
  final String description;
  final String requirements;
  final String? location;
  final WorkMode workMode;
  final EmploymentType employmentType;
  final double? salaryMin;
  final double? salaryMax;
  final String? salaryCurrency;
  final SalaryPeriod? salaryPeriod;
  final DateTime? publishedAt;
  final DateTime? applicationDeadline;

  bool get hasSalary => salaryMin != null || salaryMax != null;

  String get formattedSalary {
    if (!hasSalary) return 'Mzda neuvedena';
    String fmt(double v) => v.round().toString().replaceAllMapped(
        RegExp(r'\B(?=(\d{3})+(?!\d))'), (_) => '\u00A0');
    final range = (salaryMin != null && salaryMax != null)
        ? '${fmt(salaryMin!)} – ${fmt(salaryMax!)}'
        : salaryMin != null
            ? 'od ${fmt(salaryMin!)}'
            : 'do ${fmt(salaryMax!)}';
    final period = salaryPeriod == null ? '' : ' / ${salaryPeriod!.label}';
    return '$range ${salaryCurrency ?? ''}$period'.trim();
  }

  factory JobOfferDetail.fromJson(Map<String, dynamic> json) => JobOfferDetail(
        id: json['id'] as String,
        company: JobCompany.fromJson(json['company'] as Map<String, dynamic>),
        title: json['title'] as String,
        description: json['description'] as String,
        requirements: (json['requirements'] as String?) ?? '',
        location: json['location'] as String?,
        workMode: WorkMode.parse(json['workMode'] as String?),
        employmentType: EmploymentType.parse(json['employmentType'] as String?),
        salaryMin: (json['salaryMin'] as num?)?.toDouble(),
        salaryMax: (json['salaryMax'] as num?)?.toDouble(),
        salaryCurrency: json['salaryCurrency'] as String?,
        salaryPeriod: SalaryPeriod.parse(json['salaryPeriod'] as String?),
        publishedAt:
            json['publishedAt'] == null ? null : DateTime.parse(json['publishedAt'] as String),
        applicationDeadline: json['applicationDeadline'] == null
            ? null
            : DateTime.parse(json['applicationDeadline'] as String),
      );
}

/// `sort` query parameter of `GET /api/jobs`.
enum JobSort {
  newest('newest', 'Nejnovější'),
  salaryDesc('salary_desc', 'Nejvyšší mzda'),
  deadlineAsc('deadline_asc', 'Nejbližší uzávěrka');

  const JobSort(this.apiValue, this.label);
  final String apiValue;
  final String label;
}
