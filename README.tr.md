# ZeroSrv

Kendi sunucunda çalışan, sade bir ZeroTier ağ controller'ı ve web paneli. [English](README.md)

![Üyeler](docs/images/members.png)

- Ağ oluştur, üyeleri onayla ya da cihaz ID'siyle ekle, ad ve sabit adres ver
- Ağın IP aralığını tek tıkla değiştir; rotalar, DNS ve IPv6 dahil
- ZeroTier'in kendi diliyle trafik kuralları, etiketler ve yetenekler
- Şifreli yedek; geri yüklemede ağ ID'leri aynı kalır, üyeler kendiliğinden bağlanır
- Tek bir ağın ayarlarını ve kurallarını dışa ve içe aktarma
- Üç rol: yönetici, operatör, izleyici; istenirse yalnızca seçilen ağlarda. İsteğe bağlı iki adımlı giriş (TOTP)
- Tanımadığın cihazı engelleme: erişim alamaz, listeye ve onay bekleyenlere geri düşmez
- Türkçe ve İngilizce, açık ve koyu tema, telefonda da çalışır

## Kurulum

Docker Compose kurulu bir sunucu ve açık UDP 9993 portu yeterli. [compose.yaml](compose.yaml) ve [Dockerfile](Dockerfile) dosyalarını bir klasöre koy, `compose.yaml` içindeki `ADMIN_PASSWORD` değerini yaz ve başlat:

```bash
docker compose up -d
```

http://localhost:8080 adresini aç ve giriş yap. Bütün veriler bu dosyaların yanındaki `data` klasöründe durur. Panel imajı [Docker Hub](https://hub.docker.com/r/smgteknik/zerosrv)'da.

Panel yalnızca sunucunun kendisinden açılır. Başka bilgisayarlar için önüne HTTPS'li bir vekil (nginx, Caddy) koy ve `environment` altına `TRUSTED_PROXIES: 172.16.0.0/12,192.168.0.0/16` ekle. Örnek vekil ayarları: [deploy/hub/README.md](deploy/hub/README.md) (İngilizce).

## Neden iki container var?

| Container | Görevi |
|---|---|
| `controller` | ZeroTier'in kendisi. Ağların burada durur, cihazlarla UDP 9993 üzerinden konuşur. |
| `web` | Tarayıcıda açtığın panel. |

- **Ağlar panele bağlı değildir.** `web` yeniden başlasa ya da güncellense de cihazlar bağlı kalır.
- **Panel kimliğe dokunamaz.** Controller'ın dosyalarını okur ama değiştiremez; controller'ın da saldırılacak bir web sayfası yoktur.
- **ZeroTier'in lisansı ayrıdır.** Onu biz dağıtmıyoruz; bu yüzden `controller` imajını Docker senin sunucunda derler, `web` ise hazır iner.

İkisi de Docker içinde çalışır; sunucunun kendisine bir şey kurulmaz.

## Yedek

Ayarlar → Yedek; controller kimliğini, ağları, üyeleri ve kuralları tek bir şifreli dosyada indirir. Panel kullanıcıları dahil değildir.

**Kimliği kaybetmek tüm ağları kaybetmektir.** Kurulumdan sonra yedek al, şifresiyle birlikte sunucunun dışında sakla.

Başka sunucuya taşımak için: eskisini durdur, yenisine ZeroSrv kur, dosyayı Ayarlar'dan geri yükle. Aynı kimlikle iki controller çalıştırma. Geri yüklemeden önceki veriler `data/controller/before-restore/` altında kalır.

## ztncui'den geçiş

Ağlar, üyeler ve cihaz adları taşınır; cihazlarda işlem gerekmez. Eski dosyalar yalnızca okunur.

ztncui'yi ve onun ZeroTier'ini durdur, bir dakika bekle. Eski `zerotier-one` ve ztncui `etc` klasörlerinin yollarını yazarak ZeroSrv klasöründe çalıştır:

```bash
docker compose run --rm --user root -v /var/lib/zerotier-one:/import/zerotier:ro -v /opt/key-networks/ztncui/etc:/import/ztncui:ro web import-ztncui
```

```bash
docker compose up -d
```

Geri dönmek için `docker compose down` ile ZeroSrv'yi durdur, ztncui'yi başlat. İkisini aynı anda çalıştırma.

## Güncelleme

`compose.yaml` ve `Dockerfile` içindeki sürümü değiştir, sonra:

```bash
docker compose up -d --build
```

2.0 ve 2.1'den gelirken veriler bir kez klasöre taşınır: [deploy/hub/README.md](deploy/hub/README.md), "Updating".

## Güvenlik

- Controller'ın yönetim API'si dışarı açılmaz; yalnızca UDP 9993 açıktır.
- İki servis de root olarak çalışmaz. Controller container'ı açılırken yalnızca veri klasörünün sahibini root olarak ayarlar.
- Her işlemde rol, yalnızca sayfada değil sunucuda da kontrol edilir.
- Panel imajında kabuk ve ayrı bir .NET kurulumu yoktur.
- Erişimi kesilen üyenin trafiği saniyeler içinde durur. İstisna, controller açıldıktan sonraki ilk iki dakikadır: controller üyelerini henüz tanımaz ve kesilen cihaz bağlantılarını 30 dakikaya kadar sürdürebilir. Birini bu sürede kestiysen iki dakika sonra erişimini açıp yeniden kes.

### Giremiyor musun?

Yönetici, başka bir kullanıcının şifresini Kullanıcılar ekranından sıfırlar ya da iki adımlı girişini kapatır. Tek yönetici sensen sunucuda çalıştır:

```bash
docker compose exec web zerosrv reset-2fa KULLANICI
```

```bash
docker compose exec web zerosrv reset-password KULLANICI
```

## ZeroTier lisansı

ZeroSrv, ZeroTier'i içermez. Controller imajını Docker, `Dockerfile` ile senin makinende derler; ZeroTier bu imajın içine resmi paket deposundan kurulur ve ZeroTier'in lisansına tabidir; ağ controller'ının ticari kullanımı için ayrı koşullar vardır. Bunlara uymak kullanıcının sorumluluğundadır.

ZeroSrv'nin ZeroTier, Inc. ile bağı yoktur. ZeroTier onların markasıdır.

## Lisans

[MIT](LICENSE). [Inter](src/ZeroSrv.Web/wwwroot/fonts/Inter-LICENSE.txt) yazı tipini (OFL 1.1) ve [Lucide](src/SMG.BlazorComponents/Icons/LUCIDE-LICENSE.txt) ikonlarını (ISC) içerir.
