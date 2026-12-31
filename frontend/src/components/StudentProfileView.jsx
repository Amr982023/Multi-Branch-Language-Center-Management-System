import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { useParams, useNavigate } from "react-router-dom";
import { studentsApi, enrollmentsApi, examsApi, paymentsApi } from "../services/endpoints";
import QrImage from "../components/QrCode";
import {
  ArrowLeft,
  User,
  BookOpen,
  ClipboardList,
  Award,
  QrCode,
  Phone,
  Mail,
  MapPin,
  Target,
  FileText,
  CheckCircle2,
  XCircle,
  Printer,
  X,
  Calendar,
  Hash,
  Percent,
  ChevronRight,
  Clock,
  Layers,
  GraduationCap,
  BarChart2,
  CalendarCheck,
  IdCard,
  Wallet,
  AlertTriangle,
} from "lucide-react";

// ── Helpers ────────────────────────────────────────────────────────────────
const fmt = (d) => (d ? new Date(d).toLocaleDateString("en-GB") : "—");
const fmtDT = (d) => (d ? new Date(d).toLocaleString("en-GB") : "—");
const money = (n) => Number(n || 0).toLocaleString("en-GB");

// ── Reusable Section card ──────────────────────────────────────────────────
function Section({ title, icon: Icon, children, className = "", id }) {
  return (
    <div
      id={id}
      className={`bg-white dark:bg-gray-900 rounded-2xl shadow-sm border border-gray-100 dark:border-gray-800 p-6 ${className}`}
    >
      <div className="flex items-center gap-2 mb-5">
        <div className="w-8 h-8 rounded-lg bg-[#1A3C6E]/10 dark:bg-blue-900/30 flex items-center justify-center">
          <Icon size={16} className="text-[#1A3C6E] dark:text-blue-400" />
        </div>
        <h3 className="font-semibold text-gray-800 dark:text-gray-100 text-sm tracking-wide uppercase">
          {title}
        </h3>
      </div>
      {children}
    </div>
  );
}

// ── Info row ───────────────────────────────────────────────────────────────
function InfoRow({ label, value, icon: Icon }) {
  if (!value && value !== 0) return null;
  return (
    <div className="flex items-start gap-3 py-2.5 border-b border-gray-50 dark:border-gray-800 last:border-0">
      {Icon && (
        <Icon size={14} className="text-gray-400 mt-0.5 flex-shrink-0" />
      )}
      <span className="text-sm text-gray-500 w-28 flex-shrink-0">{label}</span>
      <span className="text-sm font-medium text-gray-800 dark:text-gray-200 text-right flex-1">
        {value}
      </span>
    </div>
  );
}

// ── Detail Drawer ──────────────────────────────────────────────────────────
function DetailDrawer({
  open,
  onClose,
  title,
  headerClass = "bg-[#1A3C6E]",
  icon: Icon,
  children,
}) {
  return (
    <>
      <div
        onClick={onClose}
        className={`fixed inset-0 z-40 bg-black/30 dark:bg-black/50 transition-opacity duration-200
          ${open ? "opacity-100 pointer-events-auto" : "opacity-0 pointer-events-none"}`}
      />
      <div
        className={`fixed top-0 right-0 z-50 h-full w-full max-w-sm bg-white dark:bg-gray-900
          shadow-2xl flex flex-col transition-transform duration-300 ease-out
          ${open ? "translate-x-0" : "translate-x-full"}`}
      >
        <div
          className={`${headerClass} px-5 py-4 flex items-center justify-between shrink-0`}
        >
          <div className="flex items-center gap-2.5">
            {Icon && <Icon size={16} className="text-white/90" />}
            <h3 className="text-sm font-semibold text-white">{title}</h3>
          </div>
          <button
            onClick={onClose}
            className="text-white/70 hover:text-white p-1 rounded transition-colors"
          >
            <X size={16} />
          </button>
        </div>
        <div className="flex-1 overflow-y-auto p-5 space-y-1">{children}</div>
      </div>
    </>
  );
}

// ── Drawer row — same rhythm as InfoRow ───────────────────────────────────
function DRow({ label, value, icon: Icon }) {
  if (value === null || value === undefined || value === "" || value === false)
    return null;
  return (
    <div className="flex items-start gap-3 py-2.5 border-b border-gray-50 dark:border-gray-800 last:border-0">
      {Icon && (
        <Icon size={13} className="text-gray-400 mt-0.5 flex-shrink-0" />
      )}
      <span className="text-sm text-gray-500 w-28 flex-shrink-0">{label}</span>
      <span className="text-sm font-medium text-gray-800 dark:text-gray-200 flex-1 text-right break-words">
        {value}
      </span>
    </div>
  );
}

// ── Enrollment Drawer ──────────────────────────────────────────────────────
function EnrollmentDrawer({ enrollment: e, open, onClose }) {
  if (!e) return null;

  const statusConfig = {
    ACTIVE: { bg: "#dcfce7", color: "#15803d" },
    COMPLETED: { bg: "#dbeafe", color: "#1d4ed8" },
    SUSPENDED: { bg: "#fee2e2", color: "#b91c1c" },
    PENDING: { bg: "#fef9c3", color: "#a16207" },
  };
  const s = statusConfig[e.status] || { bg: "#f3f4f6", color: "#4b5563" };

  return (
    <DetailDrawer
      open={open}
      onClose={onClose}
      title="Enrollment Details"
      icon={BookOpen}
    >
      <DRow icon={Layers} label="Group" value={e.groupName} />
      <DRow icon={BookOpen} label="Language" value={e.languageName} />
      <DRow icon={GraduationCap} label="Level" value={e.levelCode} />
      <DRow
        icon={CheckCircle2}
        label="Status"
        value={
          <span
            style={{ backgroundColor: s.bg, color: s.color }}
            className="text-[10px] px-2 py-0.5 rounded-full font-bold"
          >
            {e.status}
          </span>
        }
      />
      <DRow icon={Calendar} label="Enroll Date" value={fmt(e.enrollDate)} />
      <DRow icon={Hash} label="Payment Strategy" value={e.paymentStrategy} />
      <DRow
        icon={Hash}
        label="Effective Fee"
        value={e.effectiveFee != null ? `${e.effectiveFee} EGP` : null}
      />
      <DRow
        icon={Percent}
        label="Discount"
        value={e.discountPct ? `${e.discountPct}%` : null}
      />
      <DRow
        icon={Award}
        label="Scholarship"
        value={e.scholarship ? "Yes" : null}
      />

      {e.isPartial && (
        <div className="pt-3">
          <p className="text-[10px] uppercase tracking-wide text-gray-400 font-semibold mb-1">
            Partial Period
          </p>
          <DRow icon={Calendar} label="From" value={fmt(e.partialStart)} />
          <DRow icon={Calendar} label="To" value={fmt(e.partialEnd)} />
          <DRow
            icon={Hash}
            label="Partial Cost"
            value={e.partialCost != null ? `${e.partialCost} EGP` : null}
          />
        </div>
      )}

      <div className="pt-3 border-t border-gray-100 dark:border-gray-800">
        <DRow icon={Clock} label="Created" value={fmt(e.createdAt)} />
        <DRow icon={Clock} label="Modified" value={fmt(e.modifiedAt)} />
      </div>
    </DetailDrawer>
  );
}

// ── Exam Result Drawer ─────────────────────────────────────────────────────
function ExamResultDrawer({ result: r, open, onClose }) {
  if (!r) return null;
  return (
    <DetailDrawer
      open={open}
      onClose={onClose}
      title="Exam Result Details"
      icon={ClipboardList}
      headerClass={r.passed ? "bg-green-600" : "bg-red-500"}
    >
      <div
        className={`flex items-center gap-2 p-3 rounded-xl mb-1 ${
          r.passed
            ? "bg-green-50 dark:bg-green-900/20 text-green-700 dark:text-green-400"
            : "bg-red-50 dark:bg-red-900/20 text-red-600 dark:text-red-400"
        }`}
      >
        {r.passed ? <CheckCircle2 size={16} /> : <XCircle size={16} />}
        <span className="text-sm font-bold">
          {r.passed ? "Passed" : "Failed"}
        </span>
      </div>

      <DRow icon={ClipboardList} label="Exam" value={r.examTitle} />
      <DRow icon={BarChart2} label="Marks" value={r.marksObtained} />
      <DRow icon={Hash} label="Attempt" value={`#${r.attemptNumber}`} />
      <DRow icon={Hash} label="Retake" value={r.isRetake ? "Yes" : "No"} />
      {r.isRetake && r.retakeReason && (
        <DRow icon={FileText} label="Retake Reason" value={r.retakeReason} />
      )}
      <DRow icon={Clock} label="Recorded At" value={fmtDT(r.recordedAt)} />
    </DetailDrawer>
  );
}

// ── Certificate Drawer ─────────────────────────────────────────────────────
function CertificateDrawer({ cert: c, open, onClose }) {
  if (!c) return null;
  return (
    <DetailDrawer
      open={open}
      onClose={onClose}
      title="Certificate Details"
      icon={Award}
      headerClass="bg-amber-500"
    >
      <div className="flex items-center gap-4 p-4 rounded-xl border border-amber-100 dark:border-amber-900/30 bg-amber-50 dark:bg-amber-900/10 mb-1">
        <div className="w-12 h-12 rounded-xl bg-amber-100 dark:bg-amber-900/30 flex items-center justify-center flex-shrink-0">
          <Award size={22} className="text-amber-500" />
        </div>
        <div>
          <p className="font-semibold text-sm text-gray-800 dark:text-gray-200">
            {c.languageName} — {c.levelCode}
          </p>
          <p className="text-xs text-gray-500 mt-0.5">
            Issued {fmt(c.issuedAt)}
          </p>
        </div>
      </div>

      <DRow icon={Hash} label="Serial No." value={c.serialNumber} />
      <DRow icon={BookOpen} label="Language" value={c.languageName} />
      <DRow icon={GraduationCap} label="Level" value={c.levelCode} />
      <DRow icon={Calendar} label="Issued At" value={fmtDT(c.issuedAt)} />
      <div className="pt-3 border-t border-gray-100 dark:border-gray-800">
        <DRow icon={Clock} label="Created" value={fmt(c.createdAt)} />
        <DRow icon={Clock} label="Modified" value={fmt(c.modifiedAt)} />
      </div>
    </DetailDrawer>
  );
}

// ── Main page ──────────────────────────────────────────────────────────────
export default function StudentProfileView({ studentId: studentIdProp, onClose }) {
  const studentId = studentIdProp;
  const navigate = useNavigate();

  // Single drawer state — null or { type, data }
  const [drawer, setDrawer] = useState(null);
  const openDrawer = (type, data) => setDrawer({ type, data });
  const closeDrawer = () => setDrawer(null);

  // ── Queries ──
  const { data: student, isLoading } = useQuery({
    queryKey: ["student", studentId],
    queryFn: () => studentsApi.getById(studentId),
    select: (r) => r.data?.data,
    enabled: !!studentId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const { data: enrollments = [] } = useQuery({
    queryKey: ["enrollments", studentId],
    queryFn: () => enrollmentsApi.getByStudent(studentId),
    select: (r) => r.data?.data || [],
    enabled: !!studentId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const { data: examResults = [] } = useQuery({
    queryKey: ["examResults", studentId],
    queryFn: () => examsApi.getResultsByStudent(studentId),
    select: (r) => r.data?.data || [],
    enabled: !!studentId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  // The sessions he was marked in: present or absent. A role without
  // AttendanceRead gets a 403 here, so the section degrades instead of breaking
  // the page.
  // What he owes, from the same rule the debts list and the attendance screen use.
  const { data: debts } = useQuery({
    queryKey: ["studentDebts", studentId],
    queryFn: () => paymentsApi.getStudentDebts(studentId),
    select: (r) => r.data?.data || [],
    enabled: !!studentId,
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const { data: attendance } = useQuery({
    queryKey: ["studentAttendance", studentId],
    queryFn: () => studentsApi.getAttendance(studentId),
    select: (r) => r.data?.data,
    enabled: !!studentId,
    retry: false,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  // ── Loading ──
  if (isLoading) {
    return (
      <div className="min-h-screen flex items-center justify-center">
        <div className="text-center space-y-3">
          <div className="w-10 h-10 border-4 border-[#1A3C6E] border-t-transparent rounded-full animate-spin mx-auto" />
          <p className="text-gray-400 text-sm">Loading portfolio…</p>
        </div>
      </div>
    );
  }

  // ── Not found ──
  if (!student) {
    return (
      <div className="min-h-screen flex items-center justify-center">
        <div className="text-center space-y-4">
          <p className="text-gray-400">Student not found.</p>
          <button
            onClick={() => navigate(-1)}
            className="text-sm text-[#1A3C6E] underline"
          >
            Go back
          </button>
        </div>
      </div>
    );
  }

  const fullName = [
    student.person?.firstName,
    student.person?.secondName,
    student.person?.lastName,
  ]
    .filter(Boolean)
    .join(" ");
  const handlePrint = () => {
    const styleId = "lc-print-styles";
    // Remove old style if exists to always get fresh styles
    const existing = document.getElementById(styleId);
    if (existing) existing.remove();

    const style = document.createElement("style");
    style.id = styleId;
    style.textContent = `
    @media print {
      /* ── Hide everything first ── */
      body * { visibility: hidden; }

      /* ── Show only the portfolio root ── */
      #student-portfolio-root,
      #student-portfolio-root * { visibility: visible; }

      /* ── Position root to fill page ── */
      #student-portfolio-root {
        position: absolute;
        inset: 0;
        width: 100%;
        padding: 0 !important;
        overflow: visible !important;
      }

      html, body {
        overflow: visible !important;
        height: auto !important;
      }

      /* ── Hide non-print UI elements ── */
      .portfolio-noprint { display: none !important; }
      #portfolio-topbar,
      #portfolio-qr { display: none !important; }

      /* ── Hide drawers ── */
      .fixed { display: none !important; }

      /* ── Hero banner: keep but simplify ── */
      #portfolio-hero {
        background: #1A3C6E !important;
        -webkit-print-color-adjust: exact;
        print-color-adjust: exact;
        border-radius: 12px;
        margin-bottom: 16px;
        break-inside: avoid;
      }

      /* ── Stats strip ── */
      #portfolio-stats {
        display: grid !important;
        grid-template-columns: repeat(4, 1fr) !important;
        gap: 12px !important;
        margin-bottom: 16px !important;
        break-inside: avoid;
      }

      /* ── Two-column layout: stack on print ── */
      #portfolio-two-col {
        display: grid !important;
        grid-template-columns: 1fr 1fr !important;
        gap: 16px !important;
        margin-bottom: 16px !important;
      }

      /* ── Enrollments grid: 2 cols on print ── */
      #portfolio-enrollments .grid {
        grid-template-columns: repeat(2, 1fr) !important;
      }

      /* ── Certificates grid: 2 cols on print ── */
      #portfolio-certificates .grid {
        grid-template-columns: repeat(2, 1fr) !important;
      }

      /* ── Card print styling ── */
      .rounded-2xl, .rounded-xl {
        break-inside: avoid;
        border: 1px solid #e5e7eb !important;
        box-shadow: none !important;
      }

      /* ── Force colors to print ── */
      .bg-green-100, .bg-blue-100, .bg-amber-100,
      .bg-red-100, .bg-purple-100, .text-green-600,
      .text-blue-600, .text-purple-600, .text-emerald-600 {
        -webkit-print-color-adjust: exact;
        print-color-adjust: exact;
      }

      /* ── Max width and spacing ── */
      .max-w-6xl { max-width: 100% !important; margin: 0 !important; }
      .space-y-6 > * + * { margin-top: 16px !important; }

      @page {
        margin: 1.5cm;
        size: A4;
      }
    }
  `;
    document.head.appendChild(style);
    window.print();
  };
  const initials =
    (student.person?.firstName?.[0] || "") + (student.person?.lastName?.[0] || "");
  const present = attendance?.summary?.present ?? 0;
  const absent = attendance?.summary?.absent ?? 0;
  const marked = attendance?.summary?.total ?? 0;
  const attendanceRate = marked ? Math.round((present / marked) * 100) : null;
  // The API field is `status`; older builds of this page read `enrollStatus`.
  const statusOf = (e) => e.enrollStatus || e.status || "";
  const debtRows = debts || [];
  const owedTotal = debtRows.reduce((sum, d) => sum + (d.balance || 0), 0);
  const overdueTotal = debtRows
    .filter((d) => d.isOverdue)
    .reduce((sum, d) => sum + (d.balance || 0), 0);
  const activeCount = enrollments.filter((e) => statusOf(e) === "ACTIVE").length;
  const cardGroup = enrollments.find((e) => statusOf(e) === "ACTIVE") || enrollments[0];

  const statusTone = {
    ACTIVE: "bg-green-100 text-green-700 dark:bg-green-900/30 dark:text-green-400",
    COMPLETED: "bg-blue-100 text-blue-700 dark:bg-blue-900/30 dark:text-blue-400",
    SUSPENDED: "bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-400",
    PENDING: "bg-amber-100 text-amber-700 dark:bg-amber-900/30 dark:text-amber-400",
  };

  return (
    <div
      id="student-portfolio-root"
      className="min-h-screen bg-gray-50 dark:bg-gray-950 pb-14"
    >
      {/* ── Sticky action bar ── */}
      <div
        id="portfolio-topbar"
        className="portfolio-noprint sticky top-0 z-30 bg-white/95 dark:bg-gray-900/95 backdrop-blur border-b border-gray-200 dark:border-gray-800"
      >
        <div className="max-w-6xl mx-auto px-6 py-3 flex items-center gap-3">
          <button
            onClick={() => (onClose ? onClose() : navigate(-1))}
            className="flex items-center gap-2 text-sm text-gray-500 hover:text-gray-800 dark:hover:text-gray-200 transition-colors group"
          >
            <ArrowLeft
              size={16}
              className="group-hover:-translate-x-0.5 transition-transform"
            />
            {onClose ? "Close" : "Students"}
          </button>
          <ChevronRight size={14} className="text-gray-300" />
          <span className="text-sm font-medium text-gray-700 dark:text-gray-200 truncate">
            {fullName}
          </span>
          <div className="ml-auto flex items-center gap-2">
            {cardGroup && (
              <button
                onClick={() =>
                  navigate(
                    `/groups/${cardGroup.groupId}/cards?student=${studentId}`,
                  )
                }
                className="flex items-center gap-2 px-3 py-2 text-sm rounded-lg border border-gray-200 dark:border-gray-700 text-gray-600 dark:text-gray-300 hover:bg-gray-100 dark:hover:bg-gray-800 transition-colors"
              >
                <IdCard size={14} />
                QR card
              </button>
            )}
            <button
              onClick={handlePrint}
              className="flex items-center gap-2 px-3 py-2 text-sm rounded-lg bg-[#1A3C6E] text-white hover:bg-[#15315a] transition-colors"
            >
              <Printer size={14} />
              Print
            </button>
          </div>
        </div>
      </div>

      <div className="max-w-6xl mx-auto px-6 pt-6 space-y-6">
        {/* ── Hero ── */}
        <div
          id="portfolio-hero"
          className="relative overflow-hidden rounded-3xl bg-gradient-to-br from-[#16345c] via-[#1A3C6E] to-[#2E7DBF] p-7 text-white shadow-xl"
        >
          <div className="absolute -right-16 -top-16 w-56 h-56 rounded-full bg-white/5" />
          <div className="absolute -right-6 top-24 w-32 h-32 rounded-full bg-white/5" />
          <div className="relative flex items-start gap-5 flex-wrap">
            <div className="w-[76px] h-[76px] rounded-2xl bg-white/15 ring-1 ring-white/30 flex items-center justify-center flex-shrink-0 text-2xl font-bold tracking-wide">
              {initials || <User size={26} />}
            </div>

            <div className="flex-1 min-w-[220px]">
              <div className="flex items-center gap-2.5 flex-wrap">
                <h1 className="text-[26px] leading-tight font-bold tracking-tight">
                  {fullName}
                </h1>
                <span
                  className={`inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-bold ${
                    student.isActive
                      ? "bg-green-400/90 text-green-950"
                      : "bg-red-400/90 text-red-950"
                  }`}
                >
                  {student.isActive ? (
                    <CheckCircle2 size={11} />
                  ) : (
                    <XCircle size={11} />
                  )}
                  {student.isActive ? "Active" : "Inactive"}
                </span>
                {owedTotal > 0 && (
                  <span className="inline-flex items-center gap-1 px-2.5 py-0.5 rounded-full text-[11px] font-bold bg-red-500 text-white">
                    <AlertTriangle size={11} />
                    Owes {money(owedTotal)} EGP
                  </span>
                )}
              </div>
              <p className="text-blue-100/90 text-sm mt-1.5">
                {student.branchName} · {student.attendanceMode}
                {student.goalName ? ` · ${student.goalName}` : ""}
              </p>
              <div className="flex flex-wrap gap-1.5 mt-3">
                {(student.activeLanguages || []).map((l) => (
                  <span
                    key={`lang-${l}`}
                    className="text-[11px] bg-white/20 px-2.5 py-1 rounded-full font-semibold"
                  >
                    {l}
                  </span>
                ))}
                {(student.activeLevels || []).map((l) => (
                  <span
                    key={`lvl-${l}`}
                    className="text-[11px] bg-white/10 border border-white/25 px-2.5 py-1 rounded-full font-semibold"
                  >
                    {l}
                  </span>
                ))}
                {(student.person?.phone || student.person?.whatsappNumber) && (
                  <span className="text-[11px] bg-white/10 border border-white/25 px-2.5 py-1 rounded-full font-semibold flex items-center gap-1">
                    <Phone size={10} />
                    {student.person?.phone || student.person?.whatsappNumber}
                  </span>
                )}
              </div>
            </div>

            {student.qrCode && (
              <div className="bg-white rounded-2xl p-2.5 shadow-lg flex-shrink-0">
                <QrImage value={student.qrCode} size={84} level="Q" />
                <p className="text-[9px] text-center text-gray-500 font-semibold tracking-wide mt-1">
                  STUDENT QR
                </p>
              </div>
            )}
          </div>
        </div>

        {/* ── Stat strip ── */}
        <div
          id="portfolio-stats"
          className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-6 gap-3"
        >
          {[
            { label: "Enrollments", value: enrollments.length, tone: "text-[#1A3C6E] dark:text-blue-300" },
            { label: "Active", value: activeCount, tone: "text-green-600" },
            { label: "Attendance", value: attendanceRate === null ? "—" : `${attendanceRate}%`, tone: "text-emerald-600" },
            { label: "Present", value: present, tone: "text-emerald-600" },
            { label: "Absent", value: absent, tone: "text-red-600" },
            { label: "Exams passed", value: examResults.filter((r) => r.passed).length, tone: "text-purple-600" },
          ].map((stat) => (
            <div
              key={stat.label}
              className="bg-white dark:bg-gray-900 rounded-2xl border border-gray-100 dark:border-gray-800 px-4 py-3 shadow-sm"
            >
              <p className={`text-2xl font-bold leading-none ${stat.tone}`}>
                {stat.value}
              </p>
              <p className="text-[11px] text-gray-500 mt-1.5 font-medium uppercase tracking-wide">
                {stat.label}
              </p>
            </div>
          ))}
        </div>

        {/* ── Body: two columns ── */}
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-6 items-start">
          <div className="lg:col-span-2 space-y-6">
            {/* Attendance */}
            <Section id="portfolio-attendance" title="Attendance" icon={CalendarCheck}>
              {!attendance ? (
                <p className="text-sm text-gray-400 py-2">No attendance to show.</p>
              ) : (
                <>
                  <div className="grid grid-cols-2 gap-3 mb-4">
                    {[
                      { label: "Present", value: attendance.summary?.present, cls: "text-green-600", bg: "bg-green-50 dark:bg-green-900/20" },
                      { label: "Absent", value: attendance.summary?.absent, cls: "text-red-600", bg: "bg-red-50 dark:bg-red-900/20" },
                    ].map((t) => (
                      <div key={t.label} className={`rounded-xl py-3 text-center ${t.bg}`}>
                        <p className={`text-2xl font-bold leading-none ${t.cls}`}>
                          {t.value ?? 0}
                        </p>
                        <p className="text-[11px] text-gray-500 mt-1 font-medium uppercase tracking-wide">
                          {t.label}
                        </p>
                      </div>
                    ))}
                  </div>

                  {(attendance.rows || []).length === 0 ? (
                    <div className="text-center py-6 text-gray-400">
                      <CalendarCheck size={28} className="mx-auto mb-2 opacity-30" />
                      <p className="text-sm">No sessions marked yet</p>
                    </div>
                  ) : (
                    <div className="divide-y divide-gray-50 dark:divide-gray-800">
                      {(attendance.rows || []).slice(0, 12).map((r) => {
                        // Two states only: an old EXCUSED row reads as absent.
                        const isPresent = r.status === "PRESENT";
                        const tone = isPresent
                          ? "bg-green-100 text-green-700 dark:bg-green-900/30 dark:text-green-400"
                          : "bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-400";
                        return (
                          <div key={r.attendanceId} className="flex items-center gap-3 py-2.5">
                            <span className={`text-[10px] px-2 py-0.5 rounded-full font-bold ${tone}`}>
                              {r.status}
                            </span>
                            <div className="min-w-0 flex-1">
                              <p className="text-sm font-medium text-gray-800 dark:text-gray-200 truncate">
                                {r.groupName}
                              </p>
                              <p className="text-xs text-gray-500">
                                {r.languageName} · {r.levelCode} · {r.periodLabel} ·
                                session #{r.sessionNumber}
                              </p>
                            </div>
                            <span className="text-xs text-gray-500 flex-shrink-0">
                              {fmt(r.sessionDate)}
                            </span>
                          </div>
                        );
                      })}
                    </div>
                  )}
                  <p className="text-[11px] text-gray-400 mt-3">
                    Only sessions that were marked appear here. Reverted marks are left out.
                  </p>
                </>
              )}
            </Section>

            {/* Enrollments */}
            <Section id="portfolio-enrollments" title="Enrollments" icon={BookOpen}>
              {enrollments.length === 0 ? (
                <div className="text-center py-8 text-gray-400">
                  <BookOpen size={32} className="mx-auto mb-2 opacity-30" />
                  <p className="text-sm">No enrollments yet</p>
                </div>
              ) : (
                <div className="space-y-2.5">
                  {enrollments.map((e) => (
                    <button
                      key={e.id}
                      onClick={() => openDrawer("enrollment", e)}
                      className="w-full text-left flex items-center gap-4 border border-gray-100 dark:border-gray-700 rounded-xl px-4 py-3
                        hover:border-[#1A3C6E]/30 dark:hover:border-blue-700
                        hover:shadow-sm hover:bg-blue-50/30 dark:hover:bg-blue-900/10 transition-all group"
                    >
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2 flex-wrap">
                          <p className="font-semibold text-sm text-gray-800 dark:text-gray-200 truncate">
                            {e.groupName}
                          </p>
                          <span
                            className={`text-[10px] px-2 py-0.5 rounded-full font-bold ${
                              statusTone[statusOf(e)] || "bg-gray-100 text-gray-600"
                            }`}
                          >
                            {statusOf(e)}
                          </span>
                        </div>
                        <p className="text-xs text-gray-500 mt-1">
                          {e.languageName} · {e.levelCode} · {e.paymentStrategy} ·{" "}
                          <span className="font-semibold text-gray-700 dark:text-gray-300">
                            {e.effectiveFee} EGP
                          </span>
                          {e.scholarship ? " · scholarship" : ""}
                          {(e.discountPct ?? 0) > 0 ? ` · ${e.discountPct}% off` : ""}
                        </p>
                      </div>
                      <span className="text-xs text-gray-400 flex-shrink-0 hidden sm:block">
                        {fmt(e.enrollDate)}
                      </span>
                      <ChevronRight
                        size={14}
                        className="text-gray-300 dark:text-gray-600 group-hover:text-[#1A3C6E] dark:group-hover:text-blue-400 transition-colors flex-shrink-0"
                      />
                    </button>
                  ))}
                </div>
              )}
            </Section>

            {/* Exam history */}
            <Section title="Exam History" icon={ClipboardList}>
              {examResults.length === 0 ? (
                <div className="text-center py-8 text-gray-400">
                  <ClipboardList size={32} className="mx-auto mb-2 opacity-30" />
                  <p className="text-sm">No exam records yet</p>
                </div>
              ) : (
                <div className="space-y-2.5">
                  {examResults.map((r) => (
                    <button
                      key={r.id}
                      onClick={() => openDrawer("result", r)}
                      className="w-full text-left flex items-center justify-between px-4 py-3 rounded-xl
                        bg-gray-50 dark:bg-gray-800 border border-gray-100 dark:border-gray-700
                        hover:border-[#1A3C6E]/30 dark:hover:border-blue-700 hover:bg-blue-50/40 transition-all group"
                    >
                      <div className="min-w-0 flex-1">
                        <p className="font-medium text-sm text-gray-800 dark:text-gray-200 truncate">
                          {r.examTitle}
                        </p>
                        <p className="text-xs text-gray-500 mt-0.5">
                          Marks: {r.marksObtained} · Attempt #{r.attemptNumber}
                        </p>
                      </div>
                      <div className="flex items-center gap-2 flex-shrink-0 ml-3">
                        <span
                          className={`text-[10px] px-2.5 py-1 rounded-full font-bold ${
                            r.passed
                              ? "bg-green-100 text-green-700 dark:bg-green-900/30 dark:text-green-400"
                              : "bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-400"
                          }`}
                        >
                          {r.passed ? "PASS" : "FAIL"}
                        </span>
                        <ChevronRight size={13} className="text-gray-300 group-hover:text-[#1A3C6E] transition-colors" />
                      </div>
                    </button>
                  ))}
                </div>
              )}
            </Section>
          </div>

          <div className="space-y-6">
            {/* What he owes - same rule as the debts list */}
            <Section title="Outstanding Balance" icon={Wallet}>
              {owedTotal <= 0 ? (
                <div className="flex items-center gap-2 rounded-xl bg-green-50 dark:bg-green-900/20 px-3 py-2.5">
                  <CheckCircle2 size={15} className="text-green-600" />
                  <p className="text-sm font-medium text-green-700 dark:text-green-400">
                    No outstanding balance
                  </p>
                </div>
              ) : (
                <>
                  <div className="flex items-end justify-between gap-2 mb-3">
                    <div>
                      <p className="text-2xl font-bold leading-none text-red-600">
                        {money(owedTotal)}{" "}
                        <span className="text-sm font-semibold">EGP</span>
                      </p>
                      <p className="text-[11px] text-gray-500 mt-1 uppercase tracking-wide">
                        total owed
                      </p>
                    </div>
                    {overdueTotal > 0 && (
                      <span className="text-[10px] px-2 py-1 rounded-full font-bold bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-400">
                        LATE {money(overdueTotal)} EGP
                      </span>
                    )}
                  </div>

                  <div className="space-y-2">
                    {debtRows.map((d) => (
                      <div
                        key={`${d.enrollmentId}-${d.periodLabelId}`}
                        className={`rounded-xl border px-3 py-2.5 ${
                          d.isOverdue
                            ? "border-red-100 bg-red-50/60 dark:border-red-900/30 dark:bg-red-900/10"
                            : "border-amber-100 bg-amber-50/60 dark:border-amber-900/30 dark:bg-amber-900/10"
                        }`}
                      >
                        <div className="flex items-center gap-2">
                          <p className="text-sm font-semibold text-gray-800 dark:text-gray-200 truncate flex-1">
                            {d.groupName}
                          </p>
                          <span
                            className={`text-[10px] px-2 py-0.5 rounded-full font-bold ${
                              d.isOverdue
                                ? "bg-red-200 text-red-800 dark:bg-red-900/40 dark:text-red-300"
                                : "bg-amber-200 text-amber-800 dark:bg-amber-900/40 dark:text-amber-300"
                            }`}
                          >
                            {d.isOverdue ? "LATE" : "DUE"}
                          </span>
                        </div>
                        <p className="text-[11px] text-gray-500 mt-0.5">
                          {d.periodLabelName || "No period assigned"} ·{" "}
                          {d.languageName} {d.levelCode}
                          {d.dueDate ? ` · due ${fmt(d.dueDate)}` : ""}
                        </p>
                        <div className="flex items-center gap-3 mt-1.5 text-[11px] text-gray-600 dark:text-gray-400">
                          <span>
                            due{" "}
                            <b className="text-gray-800 dark:text-gray-200">
                              {money(d.effectiveFee)}
                            </b>
                          </span>
                          <span>
                            paid{" "}
                            <b className="text-gray-800 dark:text-gray-200">
                              {money(d.amountPaid)}
                            </b>
                          </span>
                          <span className="ml-auto">
                            left{" "}
                            <b className="text-red-600">{money(d.balance)}</b>
                          </span>
                        </div>
                      </div>
                    ))}
                  </div>
                  <p className="text-[11px] text-gray-400 mt-3">
                    Same rule as the debts list: due minus paid, and late once the due
                    date plus the centre's grace days has passed.
                  </p>
                </>
              )}
            </Section>

            {/* Personal information */}
            <Section title="Personal Information" icon={User}>
              <InfoRow icon={Phone} label="Phone" value={student.person?.phone} />
              <InfoRow icon={Phone} label="WhatsApp" value={student.person?.whatsappNumber} />
              <InfoRow icon={Mail} label="Email" value={student.person?.email} />
              <InfoRow icon={FileText} label="National ID" value={student.person?.nationalId} />
              <InfoRow label="Age" value={student.person?.age} />
              <InfoRow label="Gender" value={student.person?.gender} />
              <InfoRow icon={MapPin} label="Address" value={student.person?.address} />
              <InfoRow icon={Target} label="Goal" value={student.goalName} />
              <InfoRow label="Sub-Goal" value={student.nestedGoalName} />
              {student.notes && (
                <InfoRow icon={FileText} label="Notes" value={student.notes} />
              )}
            </Section>

            {/* Certificates */}
            <Section title="Certificates" icon={Award}>
              {(student.certificates || []).length === 0 ? (
                <div className="text-center py-6 text-gray-400">
                  <Award size={28} className="mx-auto mb-2 opacity-30" />
                  <p className="text-sm">No certificates yet</p>
                </div>
              ) : (
                <div className="space-y-2.5">
                  {student.certificates.map((c) => (
                    <button
                      key={c.id}
                      onClick={() => openDrawer("cert", c)}
                      className="w-full text-left flex items-center gap-3 p-3 rounded-xl
                        border border-amber-100 dark:border-amber-900/30 bg-amber-50 dark:bg-amber-900/10
                        hover:border-amber-300 hover:shadow-sm transition-all group"
                    >
                      <div className="w-9 h-9 rounded-xl bg-amber-100 dark:bg-amber-900/30 flex items-center justify-center flex-shrink-0">
                        <Award size={16} className="text-amber-500" />
                      </div>
                      <div className="flex-1 min-w-0">
                        <p className="font-semibold text-sm text-gray-800 dark:text-gray-200 truncate">
                          {c.languageName} — {c.levelCode}
                        </p>
                        <p className="text-xs text-gray-500 mt-0.5">
                          Serial: {c.serialNumber}
                        </p>
                      </div>
                      <ChevronRight size={13} className="text-amber-300 group-hover:text-amber-500 flex-shrink-0" />
                    </button>
                  ))}
                </div>
              )}
            </Section>
          </div>
        </div>
      </div>

      {/* ── Drawers (rendered outside scroll, fixed position) ── */}
      <EnrollmentDrawer
        enrollment={drawer?.type === "enrollment" ? drawer.data : null}
        open={drawer?.type === "enrollment"}
        onClose={closeDrawer}
      />
      <ExamResultDrawer
        result={drawer?.type === "result" ? drawer.data : null}
        open={drawer?.type === "result"}
        onClose={closeDrawer}
      />
      <CertificateDrawer
        cert={drawer?.type === "cert" ? drawer.data : null}
        open={drawer?.type === "cert"}
        onClose={closeDrawer}
      />
    </div>
  );
}
