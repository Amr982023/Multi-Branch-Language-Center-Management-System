import QrCode from "./QrCode";
import Centerlogo from "./Centerlogo.png";

const PER_PAGE = 8;

const styles = `
.qr-sheet { display: block; }
.qr-sheet-page {
  width: 210mm;
  min-height: 297mm;
  padding: 12mm;
  box-sizing: border-box;
  background: #ffffff;
  display: grid;
  grid-template-columns: repeat(2, 85.6mm);
  grid-auto-rows: 54mm;
  gap: 14mm 10mm;
  justify-content: center;
  align-content: start;
  margin: 0 auto 8mm;
  box-shadow: 0 2px 24px rgba(15, 23, 42, 0.16);
}
.qr-card {
  width: 85.6mm;
  height: 54mm;
  border: 0.25mm solid #cfd8e3;
  border-radius: 2.5mm;
  overflow: hidden;
  background: #ffffff;
  display: flex;
  flex-direction: column;
  break-inside: avoid;
  page-break-inside: avoid;
  -webkit-print-color-adjust: exact;
  print-color-adjust: exact;
}

/* ── header: the centre's colour, the centre's logo ── */
.qr-card__head {
  height: 13mm;
  flex: 0 0 13mm;
  display: flex;
  align-items: center;
  gap: 2.4mm;
  padding: 0 3mm;
  background: #1a3c6e;
  color: #ffffff;
}
.qr-card__logoBox {
  height: 9.4mm;
  width: 12.4mm;
  flex: 0 0 12.4mm;
  background: #ffffff;
  border-radius: 1.4mm;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
}
.qr-card__logo { height: 8.2mm; width: 11mm; object-fit: contain; }
.qr-card__headText { min-width: 0; flex: 1; }
.qr-card__branch {
  font-size: 3.1mm;
  font-weight: 700;
  line-height: 1.15;
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.qr-card__headSub {
  font-size: 2.1mm;
  letter-spacing: 0.32mm;
  text-transform: uppercase;
  opacity: 0.78;
  margin: 0.3mm 0 0;
}
.qr-card__lang {
  font-size: 2.6mm;
  font-weight: 700;
  padding: 1mm 2mm;
  border-radius: 1.2mm;
  background: rgba(255, 255, 255, 0.16);
  border: 0.2mm solid rgba(255, 255, 255, 0.35);
  white-space: nowrap;
}

/* ── body: QR + identity, no empty half ── */
.qr-card__body {
  flex: 1;
  display: flex;
  gap: 3mm;
  padding: 3mm;
  align-items: center;
  min-height: 0;
}
.qr-card__qr { width: 27mm; height: 27mm; flex: 0 0 27mm; }
.qr-card__info {
  min-width: 0;
  flex: 1;
  display: flex;
  flex-direction: column;
  justify-content: center;
  gap: 1.2mm;
}
.qr-card__name {
  font-size: 3.9mm;
  font-weight: 700;
  line-height: 1.12;
  color: #10243a;
  margin: 0;
  max-height: 9mm;
  overflow: hidden;
}
.qr-card__group {
  font-size: 2.9mm;
  font-weight: 600;
  color: #1a3c6e;
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.qr-card__chips { display: flex; gap: 1.2mm; flex-wrap: wrap; }
.qr-card__chip {
  font-size: 2.2mm;
  font-weight: 600;
  color: #334155;
  background: #eef2f7;
  border-radius: 1mm;
  padding: 0.5mm 1.4mm;
  white-space: nowrap;
}
.qr-card__phone {
  font-size: 3.1mm;
  font-weight: 700;
  color: #0f172a;
  margin: 0;
  font-variant-numeric: tabular-nums;
  letter-spacing: 0.08mm;
}

/* ── footer: who the card belongs to ── */
.qr-card__foot {
  flex: 0 0 7mm;
  height: 7mm;
  display: flex;
  align-items: center;
  gap: 2mm;
  padding: 0 3mm;
  background: #f1f5f9;
  border-top: 0.2mm solid #e2e8f0;
  min-width: 0;
}
.qr-card__footName {
  font-size: 2.3mm;
  font-weight: 700;
  color: #1a3c6e;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  max-width: 40%;
}
.qr-card__footAddr {
  font-size: 2.1mm;
  color: #64748b;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  flex: 1;
  text-align: right;
}

@page { size: A4 portrait; margin: 0; }

@media print {
  html, body { background: #ffffff !important; }
  .qr-no-print { display: none !important; }
  .qr-sheet-page { margin: 0; box-shadow: none; break-after: page; page-break-after: always; }
  .qr-sheet-page:last-child { break-after: auto; page-break-after: auto; }
}
`;

function Card({ card }) {
  return (
    <div className="qr-card">
      <div className="qr-card__head">
        <span className="qr-card__logoBox">
          <img src={Centerlogo} alt="" className="qr-card__logo" />
        </span>
        <div className="qr-card__headText">
          <p className="qr-card__branch">{card.branchName || "LinguaCore"}</p>
          <p className="qr-card__headSub">Student card</p>
        </div>
        <span className="qr-card__lang">
          {card.languageName} · {card.levelCode}
        </span>
      </div>

      <div className="qr-card__body">
        <div className="qr-card__qr">
          <QrCode
            value={card.qrCode}
            level="Q"
            margin={2}
            label={`QR for ${card.studentName}`}
          />
        </div>
        <div className="qr-card__info">
          <p className="qr-card__name">{card.studentName}</p>
          <p className="qr-card__group">{card.groupName}</p>
          <div className="qr-card__chips">
            <span className="qr-card__chip">{card.languageName}</span>
            <span className="qr-card__chip">{card.levelCode}</span>
          </div>
          <p className="qr-card__phone">{card.phone || "—"}</p>
        </div>
      </div>

      <div className="qr-card__foot">
        <span className="qr-card__footName">{card.branchName || "LinguaCore"}</span>
        <span className="qr-card__footAddr">{card.branchAddress || ""}</span>
      </div>
    </div>
  );
}

/**
 * The printable sheet: A4, 8 bank-card-size cards per page (85.6 x 54 mm), drawn in
 * millimetres so the browser's own print / Save as PDF gives an exact page - no PDF
 * library needed, and the QR is vector so it stays sharp at print resolution.
 */
export default function QrCardSheet({ cards = [] }) {
  const pages = [];
  for (let i = 0; i < cards.length; i += PER_PAGE) {
    pages.push(cards.slice(i, i + PER_PAGE));
  }

  return (
    <>
      <style>{styles}</style>
      <div className="qr-sheet">
        {pages.map((page, index) => (
          <div className="qr-sheet-page" key={index}>
            {page.map((card) => (
              <Card card={card} key={card.studentId} />
            ))}
          </div>
        ))}
      </div>
    </>
  );
}
