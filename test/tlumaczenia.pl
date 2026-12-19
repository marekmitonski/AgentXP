# Sprawdza, czy każdy napis z L.T / L.F ma komplet tłumaczeń w shared/jezyki.txt. Uruchamiać z głównego folderu.
use utf8; use strict; use open ':std', ':encoding(UTF-8)';
my (%used, %dict, $cur, $bad);
sub read_file { open my $h, '<:encoding(UTF-8)', $_[0] or die "$_[0]: $!"; local $/; my $t = <$h>; $t =~ s/\r//g; return $t; }
for my $f (glob("client/*.cs shared/*.cs server/*.cs")) {
    my $t = read_file($f);
    while ($t =~ /L\.[TF]\("((?:[^"\\]|\\.)*)"/g) { my $k = $1; $k =~ s/\\"/"/g; $used{$k} = $f; }
    # napisy tłumaczone dopiero przy wyświetlaniu
    if ($f =~ /McpHost/ && $t =~ /Labels = (.*?);/s) { my $l = $1; $used{$1} = $f while $l =~ /\{ "[a-z_]+", "([A-Z][^"]+)" \}/g; }
    if ($f =~ /ClientCore/) { $used{$1} = $f while $t =~ /(?:return|problem =|(?:BadCode|NeedsUpdate) =) "([A-ZŁŚŻ][^"]*\.)"/g; $used{'Rozłączono.'} = $f; }
}
for (split /\n/, read_file("shared/jezyki.txt")) {
    next if $_ eq '';
    if (s/^\t//) { push @{$dict{$cur}}, $_ } else { $cur = $_; print("powtórzone: $_\n"), $bad++ if $dict{$_}; $dict{$_} = []; }
}
for my $k (sort keys %used) {
    my $d = $dict{$k};
    if (!$d) { print "brak tłumaczenia ($used{$k}): $k\n"; $bad++; next }
    if (@$d != 5) { print "nie 5 języków: $k\n"; $bad++ }
    my $marks = join ' ', sort $k =~ /(\{\d\}|\\n)/g;
    for my $t (@$d) { if ($marks ne join ' ', sort $t =~ /(\{\d\}|\\n)/g) { print "inne {0} lub \\n: $t\n"; $bad++ } }
}
for (sort keys %dict) { print("nieużywane: $_\n"), $bad++ unless $used{$_} }
print $bad ? "Błędów: $bad\n" : "Tłumaczenia kompletne: " . keys(%used) . " napisów\n";
exit($bad ? 1 : 0);
