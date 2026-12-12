/// Client-side mirrors of the backend rules in `AuthContracts.cs` and the profile contracts.
class Validators {
  const Validators._();

  /// ISO 3166-1 alpha-2 country codes (the API only checks `^[A-Z]{2}$`).
  static final Set<String> isoCountryCodes = 'AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW'.split(' ').toSet();

  static final _email = RegExp(r'^[^@\s]+@[^@\s]+\.[a-zA-Z]{2,}$');

  static String? required(String? value, {int? maxLength, String label = 'Pole'}) {
    final v = value?.trim() ?? '';
    if (v.isEmpty) return '$label je povinné.';
    if (maxLength != null && v.length > maxLength) {
      return '$label může mít nejvýše $maxLength znaků.';
    }
    return null;
  }

  static String? optional(String? value, {required int maxLength, String label = 'Pole'}) {
    final v = value?.trim() ?? '';
    if (v.length > maxLength) return '$label může mít nejvýše $maxLength znaků.';
    return null;
  }

  static String? email(String? value) {
    final v = value?.trim() ?? '';
    if (v.isEmpty) return 'E-mail je povinný.';
    if (v.length > 254 || !_email.hasMatch(v)) {
      return 'E-mail musí být v platném formátu (např. jmeno@domena.cz).';
    }
    return null;
  }

  /// 12–128 characters with upper case, lower case, digit and special character.
  static String? newPassword(String? value) {
    final v = value ?? '';
    if (v.isEmpty) return 'Heslo je povinné.';
    if (v.length < 12 || v.length > 128) return 'Heslo musí mít 12 až 128 znaků.';
    if (v == v.toLowerCase()) return 'Heslo musí obsahovat alespoň jedno velké písmeno.';
    if (v == v.toUpperCase()) return 'Heslo musí obsahovat alespoň jedno malé písmeno.';
    if (!RegExp(r'\d').hasMatch(v)) return 'Heslo musí obsahovat alespoň jednu číslici.';
    if (!RegExp(r'[^\p{L}\p{N}]', unicode: true).hasMatch(v)) {
      return 'Heslo musí obsahovat alespoň jeden speciální znak.';
    }
    return null;
  }

  /// Digits plus optional leading `+`, spaces, hyphens and parentheses; 6–15 digits (E.164 limit).
  static String? phone(String? value) {
    final v = value?.trim() ?? '';
    if (v.isEmpty) return null;
    if (v.length > 30) return 'Telefon může mít nejvýše 30 znaků.';
    if (!RegExp(r'^\+?[0-9(][0-9 ()\-]*$').hasMatch(v)) {
      return 'Telefon smí obsahovat jen číslice, mezery, +, - a závorky.';
    }
    final digits = v.replaceAll(RegExp(r'\D'), '');
    if (digits.length < 6 || digits.length > 15) return 'Telefon musí mít 6 až 15 číslic.';
    return null;
  }

  static String? countryCode(String? value) {
    final v = value?.trim() ?? '';
    if (v.isEmpty) return null;
    if (!RegExp(r'^[A-Z]{2}$').hasMatch(v)) return 'Zadejte dvoupísmenný kód země (např. CZ).';
    if (!isoCountryCodes.contains(v)) return 'Neznámý kód země. Použijte kód ISO 3166-1 (např. CZ, SK, DE).';
    return null;
  }
}
