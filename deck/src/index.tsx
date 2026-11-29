import { callable, definePlugin } from "@decky/api";
import { ButtonItem, Field, PanelSection, PanelSectionRow, ToggleField, staticClasses } from "@decky/ui";
import { useEffect, useState } from "react";
import { FaMobileAlt } from "react-icons/fa";
import qrcode from "qrcode-generator";

interface Status {
  running: boolean;
  port: number;
  pin: string;
  ips: string[];
  urls: string[];
  https: string | null;
  phones: number;
  mode: string;
  error: string | null;
  version: string;
}

const getStatus = callable<[], Status>("get_status");
const setEnabled = callable<[boolean], Status>("set_enabled");
const newPin = callable<[], Status>("new_pin");

// The QR code opens the page and pairs in one go: the PIN rides in the #fragment, which never leaves the phone.
function qrFor(url: string): string {
  const qr = qrcode(0, "M");
  qr.addData(url);
  qr.make();
  return qr.createDataURL(5, 2);
}

function Content() {
  const [st, setSt] = useState<Status | null>(null);
  const [busy, setBusy] = useState(false);
  const [showPin, setShowPin] = useState(false);

  useEffect(() => {
    let alive = true;
    const load = () => getStatus().then((s) => alive && setSt(s)).catch(() => {});
    load();
    const t = setInterval(load, 2000);
    return () => { alive = false; clearInterval(t); };
  }, []);

  const run = async (f: () => Promise<Status>) => {
    setBusy(true);
    try { setSt(await f()); } finally { setBusy(false); }
  };

  if (!st) return <PanelSection><PanelSectionRow><Field label="Starting…" /></PanelSectionRow></PanelSection>;

  const url = st.urls[0];
  const phones = st.phones === 1 ? "1 phone connected" : `${st.phones} phones connected`;

  return (
    <>
      <PanelSection>
        <PanelSectionRow>
          <ToggleField label="Let phones connect" checked={st.running} disabled={busy}
            description={st.error ?? (st.running ? phones : "Off")}
            onChange={(on) => run(() => setEnabled(on))} />
        </PanelSectionRow>
      </PanelSection>

      {st.running && url && (
        <PanelSection title="Pair a phone">
          <PanelSectionRow>
            <div style={{ display: "flex", justifyContent: "center", padding: "4px 0" }}>
              <img src={qrFor(`${url}#pin=${st.pin}`)} style={{ width: 180, height: 180, imageRendering: "pixelated", borderRadius: 6 }} />
            </div>
          </PanelSectionRow>
          <PanelSectionRow>
            <div style={{ fontSize: 13, opacity: 0.8, padding: "6px 0 2px 0" }}>Scan with the phone's camera, or open</div>
            <div style={{ fontSize: 15, wordBreak: "break-all", padding: "0 0 8px 0" }}>{url}</div>
          </PanelSectionRow>
          <PanelSectionRow>
            <ButtonItem layout="below" onClick={() => setShowPin(!showPin)}>
              {showPin ? `PIN: ${st.pin}` : "Show PIN"}
            </ButtonItem>
          </PanelSectionRow>
          <PanelSectionRow>
            <ButtonItem layout="below" disabled={busy} onClick={() => run(newPin)}
              description="Paired phones will need the new PIN.">
              New PIN
            </ButtonItem>
          </PanelSectionRow>
          {st.urls.length > 1 && (
            <PanelSectionRow>
              <Field label="Other addresses" description={st.urls.slice(1).join("  ")} />
            </PanelSectionRow>
          )}
        </PanelSection>
      )}

      <PanelSection>
        <PanelSectionRow>
          <div style={{ fontSize: 12, opacity: 0.6 }}>
            CouchPad {st.version}. Works in Game Mode and Desktop Mode. Your phone and Deck must be on the same Wi-Fi
            {st.https ? ", or the QR code's https address needs Tailscale on the phone (it makes 📥 paste in one tap)." : "."}
          </div>
        </PanelSectionRow>
      </PanelSection>
    </>
  );
}

export default definePlugin(() => ({
  name: "CouchPad",
  titleView: <div className={staticClasses.Title}>CouchPad</div>,
  content: <Content />,
  icon: <FaMobileAlt />,
  onDismount() {},
}));
