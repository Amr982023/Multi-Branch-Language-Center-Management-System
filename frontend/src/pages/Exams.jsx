import { useState, useMemo, useEffect } from "react";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { useForm } from "react-hook-form";
import toast from "react-hot-toast";
import {
  examsApi,
  groupsApi,
  lookupsApi,
  enrollmentsApi,
  studentsApi,
  notificationsApi,
} from "../services/endpoints";
import { useAuthStore } from "../context/authStore";
import {
  PageHeader,
  Table,
  Modal,
  Button,
  Input,
  Select,
  Badge,
  StatCard,
  Tabs,
} from "../components/ui";
import WaButton from "../components/WaButton";
import GmailButton from "../components/GmailButton";
import {
  Plus,
  Eye,
  ClipboardList,
  Award,
  RotateCcw,
  Trophy,
  Pencil,
  Trash2,
  ArrowUpDown,
  Search,
  ChevronLeft,
  ChevronRight,
} from "lucide-react";

const PAGE_SIZE = 15;
const RANKING_PAGE_SIZE = 20;
const CURRENT_YEAR = new Date().getFullYear();
// NOTE: without a dedicated "distinct years with exams" endpoint we can't derive
// this dynamically anymore now that the list is paginated server-side. Fixed
// 6-year window (current + 5 back) — bump this if you need older years.
const YEAR_OPTIONS = Array.from({ length: 6 }, (_, i) => CURRENT_YEAR - i);

const MONTHS = [
  { value: "1", label: "January" },
  { value: "2", label: "February" },
  { value: "3", label: "March" },
  { value: "4", label: "April" },
  { value: "5", label: "May" },
  { value: "6", label: "June" },
  { value: "7", label: "July" },
  { value: "8", label: "August" },
  { value: "9", label: "September" },
  { value: "10", label: "October" },
  { value: "11", label: "November" },
  { value: "12", label: "December" },
];

const DEFAULT_FILTERS = {
  groupId: "",
  typeFilter: "",
  monthFilter: "",
  yearFilter: "",
  resultFilter: "",
};

const DEFAULT_RANK_FILTERS = {
  languageId: "",
  levelId: "",
  groupId: "",
  examId: "",
};

// ── StudentSearchPicker ───────────────────────────────────────────────────────
function StudentSearchPicker({ students = [], value, onChange, error }) {
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState(false);
  const selected = students.find((s) => s.id === value);

  const results = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return students.slice(0, 8);
    return students
      .filter((s) => {
        const fullName =
          `${s.person?.firstName ?? ""} ${s.person?.lastName ?? ""}`.toLowerCase();
        return (
          fullName.includes(q) ||
          (s.person?.phone ?? "").toLowerCase().includes(q) ||
          (s.qrCode ?? "").toLowerCase().includes(q) ||
          s.id.toLowerCase().includes(q)
        );
      })
      .slice(0, 10);
  }, [students, query]);

  return (
    <div className="space-y-1">
      <label className="block text-xs font-medium text-gray-600 dark:text-gray-400">
        Student *
      </label>
      {selected && !open ? (
        <div className="flex items-center justify-between p-2.5 border rounded-lg bg-primary-50 dark:bg-primary-900/20 border-primary-200 dark:border-primary-800">
          <div>
            <p className="text-sm font-medium dark:text-gray-100">
              {selected.person?.firstName} {selected.person?.lastName}
            </p>
            <p className="text-xs text-gray-500 dark:text-gray-400">
              {selected.person?.phone
                ? `Phone: ${selected.person.phone}`
                : `QR: ${selected.qrCode?.slice(0, 8)}…`}
            </p>
          </div>
          <button
            type="button"
            onClick={() => {
              onChange("");
              setQuery("");
            }}
            className="text-xs text-red-500 hover:text-red-700 px-2 py-1 rounded hover:bg-red-50 dark:hover:bg-red-900/20"
          >
            Change
          </button>
        </div>
      ) : (
        <div className="relative">
          <input
            type="text"
            autoFocus={open}
            value={query}
            onChange={(e) => {
              setQuery(e.target.value);
              setOpen(true);
            }}
            onFocus={() => setOpen(true)}
            placeholder="Search by name or phone number…"
            className="input w-full text-sm pr-8"
          />
          {query && (
            <button
              type="button"
              onClick={() => setQuery("")}
              className="absolute right-2 top-1/2 -translate-y-1/2 text-gray-400 hover:text-gray-600 text-xs"
            >
              ✕
            </button>
          )}
          {open && (
            <div className="absolute z-50 mt-1 w-full bg-white dark:bg-gray-800 border dark:border-gray-700 rounded-lg shadow-lg max-h-60 overflow-y-auto">
              {results.length === 0 ? (
                <p className="p-3 text-sm text-gray-400 text-center">
                  No students found
                </p>
              ) : (
                results.map((s) => (
                  <button
                    key={s.id}
                    type="button"
                    onClick={() => {
                      onChange(s.id);
                      setQuery("");
                      setOpen(false);
                    }}
                    className="w-full text-left px-3 py-2.5 hover:bg-gray-50 dark:hover:bg-gray-700 border-b dark:border-gray-700 last:border-0 transition-colors"
                  >
                    <p className="text-sm font-medium dark:text-gray-100">
                      {s.person?.firstName} {s.person?.lastName}
                    </p>
                    <p className="text-xs text-gray-400 mt-0.5 flex gap-3">
                      {s.person?.phone && <span>📞 {s.person.phone}</span>}
                      <span>📋 {s.qrCode?.slice(0, 12)}…</span>
                    </p>
                  </button>
                ))
              )}
              <div
                className="fixed inset-0 z-[-1]"
                onClick={() => setOpen(false)}
              />
            </div>
          )}
        </div>
      )}
      {error && <p className="text-xs text-red-500 mt-0.5">{error}</p>}
    </div>
  );
}

// ── ExamForm ──────────────────────────────────────────────────────────────────
function ExamForm({ initial, onSubmit, loading, groups = [], levels = [] }) {
  const {
    register,
    handleSubmit,
    watch,
    setValue,
    formState: { errors },
  } = useForm({ defaultValues: initial });

  // A new exam starts from the level's pass mark and can still be typed over.
  const selectedGroup = groups.find((g) => g.id === watch("groupId"));
  const levelDefault = levels.find(
    (l) => l.id === selectedGroup?.levelId,
  )?.passPercentage;

  useEffect(() => {
    if (!initial?.id && levelDefault != null)
      setValue("passPercentage", levelDefault);
  }, [levelDefault, initial?.id, setValue]);

  const handleValid = (data) => onSubmit(data);
  const handleInvalid = () =>
    toast.error("Please fix the highlighted fields before submitting.");

  return (
    <form
      onSubmit={handleSubmit(handleValid, handleInvalid)}
      className="space-y-3"
    >
      {initial?.id && <input type="hidden" {...register("id")} />}

      <Select
        label="Group *"
        error={errors.groupId?.message}
        {...register("groupId", { required: "Please select a group" })}
      >
        <option value="">— Select Group —</option>
        {groups.map((g) => (
          <option key={g.id} value={g.id}>
            {g.name} ({g.languageName} {g.levelCode})
          </option>
        ))}
      </Select>

      <Input
        label="Exam Title *"
        error={errors.title?.message}
        {...register("title", {
          required: "Exam title is required",
          minLength: { value: 3, message: "At least 3 characters" },
          maxLength: { value: 150, message: "Max 150 characters" },
        })}
      />

      <div className="grid grid-cols-2 gap-3">
        <Input
          label="Total Marks *"
          type="number"
          step="0.01"
          error={errors.totalMarks?.message}
          {...register("totalMarks", {
            required: "Total marks is required",
            valueAsNumber: true,
            min: { value: 1, message: "Must be at least 1" },
            max: { value: 10000, message: "Too high" },
          })}
        />
        <div>
          <Input
            label="Pass % *"
            type="number"
            step="0.01"
            error={errors.passPercentage?.message}
            {...register("passPercentage", {
              required: "Pass percentage is required",
              valueAsNumber: true,
              min: { value: 0, message: "Cannot be negative" },
              max: { value: 100, message: "Cannot exceed 100%" },
            })}
          />
          {levelDefault != null && (
            <p className="text-xs text-gray-500 dark:text-gray-400 mt-0.5">
              Level default: {levelDefault}%
            </p>
          )}
        </div>
      </div>

      <div className="grid grid-cols-2 gap-3">
        <Input
          label="Exam Date *"
          type="datetime-local"
          error={errors.examDate?.message}
          {...register("examDate", {
            required: "Exam date is required",
            validate: (v) => !!v || "Invalid date/time",
          })}
        />
        <Input
          label="Duration (mins)"
          type="number"
          error={errors.durationMins?.message}
          {...register("durationMins", {
            valueAsNumber: true,
            min: { value: 5, message: "At least 5 minutes" },
            max: { value: 480, message: "Max 8 hours (480 min)" },
          })}
        />
      </div>

      <label className="flex items-center gap-2 text-sm text-gray-600 dark:text-gray-400">
        <input
          type="checkbox"
          className="rounded"
          {...register("isFinalExam")}
        />
        Final / Level Exam
      </label>

      <div className="flex justify-end pt-2">
        <Button type="submit" loading={loading}>
          {initial?.id ? "Save Changes" : "Create Exam"}
        </Button>
      </div>
    </form>
  );
}

// ── ResultForm ────────────────────────────────────────────────────────────────
// One form for the three ways a mark changes: a new mark, a correction of an
// existing one, and a retake. The reason is required for a correction and for a
// delete, and it is stored on the row.
function ResultForm({
  mode = "add",
  exam,
  result,
  students = [],
  onSubmit,
  loading,
}) {
  const {
    register,
    handleSubmit,
    formState: { errors },
  } = useForm({
    defaultValues:
      mode === "add"
        ? { marksObtained: "", isRetake: false, reason: "" }
        : { marksObtained: result?.marksObtained ?? "", reason: "" },
  });
  const [studentId, setStudentId] = useState("");
  const totalMarks = exam?.totalMarks ?? 0;
  const isAdd = mode === "add";

  const handleValid = (d) => {
    const marks = Number(d.marksObtained);
    if (isAdd) {
      if (!studentId) {
        toast.error("Please select a student");
        return;
      }
      onSubmit({
        examId: exam.id,
        studentId,
        marksObtained: marks,
        isRetake: !!d.isRetake,
        retakeReason: d.reason || null,
      });
      return;
    }
    if (mode === "correct") {
      onSubmit({ id: result.id, marksObtained: marks, reason: d.reason });
      return;
    }
    onSubmit({
      examId: exam.id,
      studentId: result.studentId,
      marksObtained: marks,
      isRetake: true,
      retakeReason: d.reason,
    });
  };
  const handleInvalid = () =>
    toast.error("Please fix the highlighted fields before submitting.");

  return (
    <form
      onSubmit={handleSubmit(handleValid, handleInvalid)}
      className="space-y-3"
    >
      {isAdd ? (
        <StudentSearchPicker
          students={students}
          value={studentId}
          onChange={setStudentId}
        />
      ) : (
        <div className="p-2.5 border rounded-lg bg-gray-50 dark:bg-gray-900">
          <p className="text-sm font-medium dark:text-gray-100">
            {result?.studentName}
          </p>
          <p className="text-xs text-gray-500 dark:text-gray-400">
            Attempt {result?.attemptNumber} · {result?.marksObtained}/
            {exam?.totalMarks}
            {mode === "retake" ? " · this becomes a new attempt" : ""}
          </p>
        </div>
      )}

      <Input
        label={`Marks Obtained * ${totalMarks ? `(max: ${totalMarks})` : ""}`}
        type="number"
        step="0.01"
        error={errors.marksObtained?.message}
        {...register("marksObtained", {
          required: "Marks obtained is required",
          valueAsNumber: true,
          min: { value: 0, message: "Cannot be negative" },
          ...(totalMarks > 0 && {
            max: {
              value: totalMarks,
              message: `Cannot exceed total marks (${totalMarks})`,
            },
          }),
        })}
      />

      {isAdd && (
        <label className="flex items-center gap-2 text-sm text-gray-600 dark:text-gray-400">
          <input type="checkbox" className="rounded" {...register("isRetake")} />
          Retake of an earlier attempt
        </label>
      )}

      {!isAdd && (
        <Input
          label="Reason *"
          error={errors.reason?.message}
          {...register("reason", {
            required: "A reason is required",
            maxLength: { value: 300, message: "Max 300 characters" },
          })}
        />
      )}

      <div className="flex justify-end pt-2">
        <Button type="submit" loading={loading}>
          {mode === "correct"
            ? "Save Correction"
            : mode === "retake"
              ? "Save Retake"
              : "Save Result"}
        </Button>
      </div>
    </form>
  );
}

// ── ExamDetail ────────────────────────────────────────────────────────────────
function ExamDetail({ exam, onClose, branchId }) {
  const qc = useQueryClient();
  const [tab, setTab] = useState("results");
  const [addResult, setAddResult] = useState(false);
  const [correcting, setCorrecting] = useState(null);
  const [retaking, setRetaking] = useState(null);
  const [voiding, setVoiding] = useState(null);
  const [voidReason, setVoidReason] = useState("");
  const [marksSort, setMarksSort] = useState("desc"); // "desc" | "asc"

  const { data: resData, refetch } = useQuery({
    queryKey: ["results", exam.id],
    queryFn: () => examsApi.getResults(exam.id),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const { data: rankData, refetch: refetchRanking } = useQuery({
    queryKey: ["ranking-exam", exam.id],
    queryFn: () => examsApi.getRankingByExam(exam.id),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const { data: enrRes } = useQuery({
    queryKey: ["enr-g", exam.groupId],
    queryFn: () => enrollmentsApi.getByGroup(exam.groupId),
    enabled: !!exam.groupId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const { data: studentsRes } = useQuery({
    queryKey: ["students", branchId],
    queryFn: () => studentsApi.getByBranch(branchId),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  // Who the exam is expected to cover: the group's open enrollments.
  const activeEnrollments = useMemo(() => {
    const enrollments = enrRes?.data?.data || [];
    return enrollments.filter(
      (e) =>
        !["DROPPED", "COMPLETED", "EXITED_REFUNDED", "CANCELLED"].includes(
          e.status,
        ),
    );
  }, [enrRes]);

  // The picker is for a mark that does not exist yet. A student who already has a
  // mark is corrected or retaken from their row, so a typo is never "fixed" by
  // adding a second attempt.
  const enrolledStudents = useMemo(() => {
    const allStudents = studentsRes?.data?.data || [];
    const existingResults = resData?.data?.data || [];
    const activeIds = new Set(activeEnrollments.map((e) => e.studentId));
    const markedIds = new Set(existingResults.map((r) => r.studentId));
    return allStudents.filter(
      (s) => activeIds.has(s.id) && !markedIds.has(s.id),
    );
  }, [activeEnrollments, studentsRes, resData]);

  const refreshAfterMarkChange = () => {
    refetch();
    refetchRanking();
    qc.invalidateQueries(["exams"]);
    qc.invalidateQueries(["exams-count"]);
    qc.invalidateQueries(["exams-count-total"]);
    qc.invalidateQueries(["exams-count-final"]);
    qc.invalidateQueries(["exams-count-regular"]);
    qc.invalidateQueries(["exam-ranking"]);
    qc.invalidateQueries(["exam-options"]);
  };

  const resultMut = useMutation({
    mutationFn: (d) => examsApi.addResult(d),
    onSuccess: (res) => {
      toast.success("Result saved");
      refreshAfterMarkChange();
      setAddResult(false);
      setRetaking(null);
      const resultId = res?.data?.data?.id;
      const passed = res?.data?.data?.passed;
      const certificateId = res?.data?.data?.certificateId;
      if (resultId) {
        notificationsApi.examMarksGmail(resultId).catch(() => {});
        if (!passed) notificationsApi.failedExamGmail(resultId).catch(() => {});
        if (passed && certificateId)
          notificationsApi.levelCertificateGmail(certificateId).catch(() => {});
      }
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const correctMut = useMutation({
    mutationFn: (d) => examsApi.correctResult(d),
    onSuccess: () => {
      toast.success("Mark corrected");
      setCorrecting(null);
      refreshAfterMarkChange();
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const voidMut = useMutation({
    mutationFn: ({ id, reason }) => examsApi.deleteResult(id, reason),
    onSuccess: () => {
      toast.success("Mark deleted");
      setVoiding(null);
      setVoidReason("");
      refreshAfterMarkChange();
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const issueCertMut = useMutation({
    mutationFn: (resultId) => examsApi.issueCertificate(resultId),
    onSuccess: () => {
      toast.success("Certificate issued");
      refreshAfterMarkChange();
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const results = useMemo(() => {
    const list = resData?.data?.data || [];
    const sorted = [...list].sort((a, b) => b.marksObtained - a.marksObtained);
    return marksSort === "asc" ? sorted.reverse() : sorted;
  }, [resData, marksSort]);
  const rankings = rankData?.data?.data || [];
  const passed = results.filter((r) => r.passed).length;
  const failed = results.filter((r) => !r.passed).length;
  const expected = activeEnrollments.length;
  const unmarked = Math.max(expected - results.length, 0);

  return (
    <Modal open onClose={onClose} title={`${exam.title} — Details`} size="xl">
      <div className="grid grid-cols-3 gap-3 mb-4 p-4 bg-gray-50 dark:bg-gray-900 rounded-lg">
        {[
          ["Group", exam.groupName],
          ["Language", exam.languageName],
          ["Level", exam.levelCode],
          ["Total Marks", exam.totalMarks],
          ["Pass %", `${exam.passPercentage}%`],
          ["Duration", `${exam.durationMins} min`],
          ["Final Exam", exam.isFinalExam ? "Yes" : "No"],
          ["Custom", exam.isCustom ? "Yes" : "No"],
          ["Date", new Date(exam.examDate).toLocaleString()],
        ].map(([l, v]) => (
          <div key={l}>
            <p className="text-xs text-gray-500">{l}</p>
            <p className="text-sm font-medium dark:text-gray-200">{v}</p>
          </div>
        ))}
      </div>

      <div className="flex flex-wrap items-center gap-3 mb-3">
        <span className="text-sm text-green-600 font-medium">
          ✓ {passed} passed
        </span>
        <span className="text-sm text-red-500 font-medium">
          ✗ {failed} failed
        </span>
        {expected > 0 && (
          <span className="text-sm text-gray-500 dark:text-gray-400">
            {results.length} of {expected} marked
            {unmarked > 0 ? ` · ${unmarked} still missing` : ""}
          </span>
        )}
        <Button
          variant="secondary"
          icon={Plus}
          onClick={() => setAddResult(true)}
          disabled={enrolledStudents.length === 0}
          className="ml-auto"
        >
          Add Result
        </Button>
      </div>

      <Tabs
        tabs={[
          { key: "results", label: "Results", count: results.length },
          { key: "ranking", label: "Rankings", count: rankings.length },
        ]}
        active={tab}
        onChange={setTab}
      />

      {tab === "results" && (
        <>
          <div className="flex justify-end mt-3 mb-1">
            <button
              type="button"
              onClick={() =>
                setMarksSort((s) => (s === "desc" ? "asc" : "desc"))
              }
              title="Toggle marks sort order"
              className="flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-medium bg-gray-100 text-gray-600 hover:bg-gray-200 dark:bg-gray-800 dark:text-gray-300 dark:hover:bg-gray-700 transition-colors"
            >
              <ArrowUpDown size={12} />
              Marks: {marksSort === "desc" ? "Highest first" : "Lowest first"}
            </button>
          </div>

          <Table
            columns={[
              { key: "studentName", label: "Student" },
              {
                key: "marksObtained",
                label: "Marks",
                render: (r) => `${r.marksObtained}/${exam.totalMarks}`,
              },
              {
                key: "percentage",
                label: "%",
                render: (r) => `${r.percentage}%`,
              },
              {
                key: "passed",
                label: "Result",
                render: (r) => (
                  <Badge
                    label={r.passed ? "PASSED" : "FAILED"}
                    color={
                      r.passed
                        ? "bg-green-100 text-green-800"
                        : "bg-red-100 text-red-800"
                    }
                  />
                ),
              },
              { key: "attemptNumber", label: "Attempt" },
              {
                key: "certificateSerialNumber",
                label: "Certificate",
                render: (r) =>
                  r.certificateSerialNumber ? (
                    <span className="text-xs font-mono">
                      {r.certificateSerialNumber.slice(0, 8)}…
                    </span>
                  ) : exam.isFinalExam && r.passed ? (
                    <button
                      type="button"
                      onClick={() => issueCertMut.mutate(r.id)}
                      className="text-xs text-primary-700 dark:text-primary-400 hover:underline"
                    >
                      Issue certificate
                    </button>
                  ) : (
                    "—"
                  ),
              },
              {
                key: "actions",
                label: "",
                render: (r) => (
                  <div className="flex items-center gap-1">
                    <button
                      title="Correct this mark"
                      onClick={() => setCorrecting(r)}
                      className="p-1.5 hover:bg-gray-100 dark:hover:bg-gray-700 rounded text-gray-500 dark:text-gray-400"
                    >
                      <Pencil size={14} />
                    </button>
                    <button
                      title="Record a retake"
                      onClick={() => setRetaking(r)}
                      className="p-1.5 hover:bg-gray-100 dark:hover:bg-gray-700 rounded text-gray-500 dark:text-gray-400"
                    >
                      <RotateCcw size={14} />
                    </button>
                    <button
                      title="Delete this mark"
                      onClick={() => {
                        setVoiding(r);
                        setVoidReason("");
                      }}
                      className="p-1.5 hover:bg-red-50 dark:hover:bg-red-900/20 rounded text-red-500"
                    >
                      <Trash2 size={14} />
                    </button>
                  </div>
                ),
              },
              {
                key: "whatsapp",
                label: "WhatsApp",
                render: (r) => (
                  <div className="flex flex-col gap-1">
                    <WaButton
                      label="Send marks"
                      onSend={() => notificationsApi.examMarksWhatsApp(r.id)}
                    />
                    {!r.passed && (
                      <WaButton
                        label="Send remedial"
                        onSend={() => notificationsApi.failedExamWhatsApp(r.id)}
                      />
                    )}
                    {r.certificateId && (
                      <WaButton
                        label="Send certificate"
                        onSend={() =>
                          notificationsApi.levelCertificateWhatsApp(
                            r.certificateId,
                          )
                        }
                      />
                    )}
                  </div>
                ),
              },
              {
                key: "gmail",
                label: "Gmail",
                render: (r) => (
                  <div className="flex flex-col gap-1">
                    <GmailButton
                      label="Send marks"
                      onSend={() => notificationsApi.examMarksGmail(r.id)}
                    />
                    {!r.passed && (
                      <GmailButton
                        label="Send remedial"
                        onSend={() => notificationsApi.failedExamGmail(r.id)}
                      />
                    )}
                    {r.certificateId && (
                      <GmailButton
                        label="Send certificate"
                        onSend={() =>
                          notificationsApi.levelCertificateGmail(
                            r.certificateId,
                          )
                        }
                      />
                    )}
                  </div>
                ),
              },
            ]}
            data={results}
          />
        </>
      )}

      {tab === "ranking" && (
        <>
          <p className="mt-3 mb-2 text-xs text-gray-500 dark:text-gray-400">
            Ranked on each student&apos;s best attempt, as a percentage of the
            paper. Equal scores share a rank.
          </p>
          <Table
            columns={[
              {
                key: "rank",
                label: "Rank",
                render: (r) => <RankingMedal rank={r.rank} />,
              },
              { key: "studentName", label: "Student" },
              {
                key: "bestPercent",
                label: "Best %",
                render: (r) => `${r.bestPercent}%`,
              },
              {
                key: "averagePercent",
                label: "Avg %",
                render: (r) => `${r.averagePercent}%`,
              },
              { key: "attempts", label: "Attempts" },
              {
                key: "passed",
                label: "Result",
                render: (r) => (
                  <Badge
                    label={r.passed ? "PASSED" : "NOT PASSED"}
                    color={
                      r.passed
                        ? "bg-green-100 text-green-800"
                        : "bg-gray-100 text-gray-600"
                    }
                  />
                ),
              },
            ]}
            data={rankings}
          />
        </>
      )}

      <Modal
        open={addResult}
        onClose={() => setAddResult(false)}
        title="Add Exam Result"
        size="sm"
      >
        <ResultForm
          exam={exam}
          students={enrolledStudents}
          onSubmit={resultMut.mutate}
          loading={resultMut.isPending}
        />
      </Modal>

      <Modal
        open={!!correcting}
        onClose={() => setCorrecting(null)}
        title="Correct a mark"
        size="sm"
      >
        <ResultForm
          mode="correct"
          exam={exam}
          result={correcting}
          onSubmit={correctMut.mutate}
          loading={correctMut.isPending}
        />
      </Modal>

      <Modal
        open={!!retaking}
        onClose={() => setRetaking(null)}
        title="Record a retake"
        size="sm"
      >
        <ResultForm
          mode="retake"
          exam={exam}
          result={retaking}
          onSubmit={resultMut.mutate}
          loading={resultMut.isPending}
        />
      </Modal>

      <Modal
        open={!!voiding}
        onClose={() => setVoiding(null)}
        title="Delete a mark"
        size="sm"
      >
        <div className="space-y-3">
          <p className="text-sm text-gray-600 dark:text-gray-400">
            {voiding?.studentName} · {voiding?.marksObtained}/
            {exam.totalMarks}. The mark is hidden from results and rankings and
            the reason stays on the record.
          </p>
          <Input
            label="Reason *"
            value={voidReason}
            onChange={(e) => setVoidReason(e.target.value)}
          />
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setVoiding(null)}>
              Cancel
            </Button>
            <Button
              loading={voidMut.isPending}
              disabled={!voidReason.trim()}
              onClick={() =>
                voidMut.mutate({ id: voiding.id, reason: voidReason.trim() })
              }
            >
              Delete mark
            </Button>
          </div>
        </div>
      </Modal>
    </Modal>
  );
}

// ── RankingMedal ──────────────────────────────────────────────────────────────
function RankingMedal({ rank }) {
  if (rank === 1) return <span title="1st place">🥇</span>;
  if (rank === 2) return <span title="2nd place">🥈</span>;
  if (rank === 3) return <span title="3rd place">🥉</span>;
  return (
    <span className="text-sm font-bold text-gray-500 dark:text-gray-400">
      #{rank}
    </span>
  );
}

// ── RankingsSection ───────────────────────────────────────────────────────────
// Server-side aggregation now: one paginated request per Apply, instead of
// fetching every exam's raw results and aggregating in the browser.
//
// NOTE: the Language → Level → Group cascade below reads g.languageId and
// g.levelId off each group in `groups`. As of this version the backend's
// GroupResponse now includes a real LevelId (distinct from LanguageLevelId),
// so this cascade populates correctly. If levelOptions/groupOptions ever go
// empty again, check that the API is still sending levelId on groups.
function RankingsSection({ groups = [], branchId }) {
  const [draftRankFilters, setDraftRankFilters] = useState({
    ...DEFAULT_RANK_FILTERS,
  });
  const [appliedRankFilters, setAppliedRankFilters] = useState({
    ...DEFAULT_RANK_FILTERS,
  });
  const [rankPage, setRankPage] = useState(1);

  const setRankDraft = (key, value) => {
    setDraftRankFilters((prev) => {
      const next = { ...prev, [key]: value };
      // cascading resets, mirrors the language → level → group → exam narrowing
      if (key === "languageId") {
        next.levelId = "";
        next.groupId = "";
        next.examId = "";
      } else if (key === "levelId") {
        next.groupId = "";
        next.examId = "";
      } else if (key === "groupId") {
        next.examId = "";
      }
      return next;
    });
  };

  const applyRankFilters = (e) => {
    e?.preventDefault?.();
    setAppliedRankFilters(draftRankFilters);
    setRankPage(1);
  };

  const resetRankFilters = () => {
    setDraftRankFilters({ ...DEFAULT_RANK_FILTERS });
    setAppliedRankFilters({ ...DEFAULT_RANK_FILTERS });
    setRankPage(1);
  };

  const isAnyRankFilterActive = useMemo(
    () =>
      Object.entries(appliedRankFilters).some(
        ([k, v]) => v !== DEFAULT_RANK_FILTERS[k],
      ) ||
      Object.entries(draftRankFilters).some(
        ([k, v]) => v !== DEFAULT_RANK_FILTERS[k],
      ),
    [appliedRankFilters, draftRankFilters],
  );

  const hasUnappliedRankChanges = useMemo(
    () =>
      JSON.stringify(draftRankFilters) !== JSON.stringify(appliedRankFilters),
    [draftRankFilters, appliedRankFilters],
  );

  // ── Dropdown option lists ──────────────────────────────────────────────────
  // Language/Level/Group options are derived client-side from the already-loaded
  // `groups` lookup (small, loaded once) — no network call for these.
  // Each group in `groups` carries languageId/levelId fields (Level.Id, not the
  // LanguageLevel join id) alongside the display languageName/levelCode used
  // elsewhere on this page.
  const languageOptions = useMemo(() => {
    const seen = new Map();
    groups.forEach((g) => {
      if (g.languageId && !seen.has(g.languageId)) {
        seen.set(g.languageId, g.languageName);
      }
    });
    return [...seen.entries()].map(([id, name]) => ({ id, name }));
  }, [groups]);

  const levelOptions = useMemo(() => {
    const source = draftRankFilters.languageId
      ? groups.filter((g) => g.languageId === draftRankFilters.languageId)
      : groups;
    const seen = new Map();
    source.forEach((g) => {
      if (g.levelId && !seen.has(g.levelId)) {
        seen.set(g.levelId, g.levelCode);
      }
    });
    return [...seen.entries()].map(([id, code]) => ({ id, code }));
  }, [groups, draftRankFilters.languageId]);

  const groupOptions = useMemo(
    () =>
      groups.filter((g) => {
        if (
          draftRankFilters.languageId &&
          g.languageId !== draftRankFilters.languageId
        )
          return false;
        if (draftRankFilters.levelId && g.levelId !== draftRankFilters.levelId)
          return false;
        return true;
      }),
    [groups, draftRankFilters.languageId, draftRankFilters.levelId],
  );

  // Lightweight dropdown-source query — reactive to draft selections (cascading
  // select UX, same pattern as the Language→Level dropdown elsewhere in the app),
  // not gated behind Apply since it only populates a picklist, not the data table.
  const examOptionsParams = {
    ...(draftRankFilters.groupId && { groupId: draftRankFilters.groupId }),
    ...(!draftRankFilters.groupId &&
      draftRankFilters.languageId && {
        languageId: draftRankFilters.languageId,
      }),
    ...(!draftRankFilters.groupId &&
      draftRankFilters.levelId && { levelId: draftRankFilters.levelId }),
  };
  const { data: examOptRes } = useQuery({
    queryKey: ["exam-options", branchId, examOptionsParams],
    queryFn: () => examsApi.getOptions(branchId, examOptionsParams),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const examOptions = examOptRes?.data?.data || [];

  // ── Main ranking aggregate query — one request per Apply / page change ─────
  const rankQueryParams = {
    page: rankPage,
    pageSize: RANKING_PAGE_SIZE,
    ...(appliedRankFilters.examId && { examId: appliedRankFilters.examId }),
    ...(!appliedRankFilters.examId &&
      appliedRankFilters.groupId && { groupId: appliedRankFilters.groupId }),
    ...(!appliedRankFilters.examId &&
      !appliedRankFilters.groupId &&
      appliedRankFilters.languageId && {
        languageId: appliedRankFilters.languageId,
      }),
    ...(!appliedRankFilters.examId &&
      !appliedRankFilters.groupId &&
      appliedRankFilters.levelId && { levelId: appliedRankFilters.levelId }),
  };

  const {
    data: rankRes,
    isLoading,
    isFetching,
  } = useQuery({
    queryKey: ["exam-ranking", branchId, rankQueryParams],
    queryFn: () => examsApi.getRankingByBranch(branchId, rankQueryParams),
    enabled: !!branchId,
    keepPreviousData: true,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const pagedData = rankRes?.data?.data;
  const pagedRankings = pagedData?.items || [];
  const totalCount = pagedData?.totalCount ?? 0;
  const totalRankPages = pagedData?.totalPages ?? 1;

  // Medals follow the rank number, not the row position: two students who share
  // first place are both gold, and nobody is handed a bronze for standing third.
  const podium = useMemo(() => {
    const byRank = new Map();
    pagedRankings.forEach((r) => {
      if (r.rank <= 3 && !byRank.has(r.rank)) byRank.set(r.rank, r);
    });
    return [2, 1, 3].map((rank) => byRank.get(rank)).filter(Boolean);
  }, [pagedRankings]);

  const scopeLabel = useMemo(() => {
    const parts = [];
    if (appliedRankFilters.examId) {
      const e = examOptions.find((x) => x.id === appliedRankFilters.examId);
      if (e) parts.push(`Exam: ${e.title}`);
    } else if (appliedRankFilters.groupId) {
      const g = groups.find((x) => x.id === appliedRankFilters.groupId);
      if (g) parts.push(`Group: ${g.name}`);
    }
    if (appliedRankFilters.languageId) {
      const l = languageOptions.find(
        (x) => x.id === appliedRankFilters.languageId,
      );
      if (l) parts.push(`Language: ${l.name}`);
    }
    if (appliedRankFilters.levelId) {
      const l = levelOptions.find((x) => x.id === appliedRankFilters.levelId);
      if (l) parts.push(`Level: ${l.code}`);
    }
    return parts.length ? parts.join(" · ") : "All exams (branch-wide)";
  }, [appliedRankFilters, examOptions, groups, languageOptions, levelOptions]);

  return (
    <div className="space-y-4">
      <div className="card">
        <form
          onSubmit={applyRankFilters}
          className="p-4 border-b dark:border-gray-700"
        >
          <div className="flex flex-wrap items-end gap-3">
            <div>
              <label className="label text-xs mb-1 block">Language</label>
              <select
                className="input w-40 text-sm"
                value={draftRankFilters.languageId}
                onChange={(e) => setRankDraft("languageId", e.target.value)}
              >
                <option value="">All Languages</option>
                {languageOptions.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label className="label text-xs mb-1 block">Level</label>
              <select
                className="input w-32 text-sm"
                value={draftRankFilters.levelId}
                onChange={(e) => setRankDraft("levelId", e.target.value)}
                disabled={levelOptions.length === 0}
              >
                <option value="">All Levels</option>
                {levelOptions.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.code}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label className="label text-xs mb-1 block">Group</label>
              <select
                className="input w-52 text-sm"
                value={draftRankFilters.groupId}
                onChange={(e) => setRankDraft("groupId", e.target.value)}
                disabled={groupOptions.length === 0}
              >
                <option value="">All Groups</option>
                {groupOptions.map((g) => (
                  <option key={g.id} value={g.id}>
                    {g.name} ({g.languageName} {g.levelCode})
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label className="label text-xs mb-1 block">Specific Exam</label>
              <select
                className="input w-56 text-sm"
                value={draftRankFilters.examId}
                onChange={(e) => setRankDraft("examId", e.target.value)}
                disabled={examOptions.length === 0}
              >
                <option value="">All Exams in Scope</option>
                {examOptions.map((e) => (
                  <option key={e.id} value={e.id}>
                    {e.title} — {e.groupName}
                  </option>
                ))}
              </select>
            </div>

            <Button
              type="submit"
              icon={Search}
              variant={hasUnappliedRankChanges ? "primary" : "secondary"}
              loading={isFetching && !isLoading}
              className="self-end"
            >
              Apply
            </Button>

            <button
              type="button"
              onClick={resetRankFilters}
              disabled={!isAnyRankFilterActive}
              title="Reset ranking filters"
              className={`flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-medium transition-colors self-end ${isAnyRankFilterActive ? "bg-red-50 text-red-600 hover:bg-red-100 dark:bg-red-900/20 dark:text-red-400 border border-red-200 dark:border-red-800" : "bg-gray-100 text-gray-400 dark:bg-gray-800 dark:text-gray-600 cursor-default"}`}
            >
              <RotateCcw size={12} /> Reset
            </button>
            <span className="text-xs text-gray-400 pb-1 ml-auto">
              {totalCount} students ranked
            </span>
          </div>
          <p className="mt-2 text-xs text-gray-500 dark:text-gray-400 flex items-center gap-1.5">
            <Trophy size={11} /> Ranking scope:{" "}
            <span className="font-medium text-gray-700 dark:text-gray-300">
              {scopeLabel}
            </span>
          </p>
        </form>

        {rankPage === 1 && !isLoading && podium.length > 0 && (
          <div className="px-4 pt-4 pb-2">
            <div className="flex items-end justify-center gap-3 mb-4">
              {podium.map((row) => (
                <div
                  key={row.studentId}
                  className="flex flex-col items-center gap-1 w-36"
                >
                  <span className={row.rank === 1 ? "text-3xl" : "text-2xl"}>
                    {row.rank === 1 ? "🥇" : row.rank === 2 ? "🥈" : "🥉"}
                  </span>
                  <p className="text-xs font-semibold text-center leading-tight dark:text-gray-200 truncate w-full">
                    {row.studentName}
                  </p>
                  <div
                    className={`w-full rounded-t-lg flex items-center justify-center ${
                      row.rank === 1
                        ? "h-20 bg-amber-100 dark:bg-amber-900/40 border-2 border-amber-300 dark:border-amber-700"
                        : row.rank === 2
                          ? "h-14 bg-gray-200 dark:bg-gray-700"
                          : "h-10 bg-orange-100 dark:bg-orange-900/30"
                    }`}
                  >
                    <span className="text-sm font-bold text-gray-700 dark:text-gray-200">
                      {row.averagePercent.toFixed(1)}%
                    </span>
                  </div>
                </div>
              ))}
            </div>
          </div>
        )}

        <Table
          loading={isLoading}
          emptyMsg="No results found for this scope."
          data={pagedRankings}
          columns={[
            {
              key: "rank",
              label: "Rank",
              render: (r) => <RankingMedal rank={r.rank} />,
            },
            {
              key: "studentName",
              label: "Student",
              render: (r) => (
                <span
                  className={
                    r.rank <= 3 ? "font-semibold dark:text-gray-100" : ""
                  }
                >
                  {r.studentName}
                </span>
              ),
            },
            {
              key: "averagePercent",
              label: "Avg %",
              render: (r) => (
                <span className="font-medium tabular-nums">
                  {r.averagePercent.toFixed(2)}%
                </span>
              ),
            },
            {
              key: "bestPercent",
              label: "Best %",
              render: (r) => (
                <span className="tabular-nums text-green-600 dark:text-green-400">
                  {r.bestPercent.toFixed(2)}%
                </span>
              ),
            },
            {
              key: "examsCount",
              label: "Exams",
              render: (r) => (
                <span className="tabular-nums">{r.examsCount}</span>
              ),
            },
            {
              key: "attempts",
              label: "Attempts",
              render: (r) => <span className="tabular-nums">{r.attempts}</span>,
            },
            {
              key: "passed",
              label: "Status",
              render: (r) => (
                <Badge
                  label={r.passed ? "PASSED" : "NOT PASSED"}
                  color={
                    r.passed
                      ? "bg-green-100 text-green-800"
                      : "bg-gray-100 text-gray-600"
                  }
                />
              ),
            },
          ]}
        />

        {totalRankPages > 1 && (
          <div className="flex items-center justify-between px-4 py-3 border-t dark:border-gray-700">
            <span className="text-xs text-gray-500">
              Page {rankPage} of {totalRankPages} · {totalCount} students
            </span>
            <div className="flex gap-2">
              <button
                disabled={rankPage === 1}
                onClick={() => setRankPage((p) => p - 1)}
                className="btn-secondary disabled:opacity-40 text-xs px-3 py-1"
              >
                ← Prev
              </button>
              <button
                disabled={rankPage === totalRankPages}
                onClick={() => setRankPage((p) => p + 1)}
                className="btn-secondary disabled:opacity-40 text-xs px-3 py-1"
              >
                Next →
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

// ── Main Page ─────────────────────────────────────────────────────────────────
export default function Exams() {
  const { branchId } = useAuthStore();
  const qc = useQueryClient();

  const [draftFilters, setDraftFilters] = useState({ ...DEFAULT_FILTERS });
  const [appliedFilters, setAppliedFilters] = useState({ ...DEFAULT_FILTERS });
  const [page, setPage] = useState(1);

  const [modal, setModal] = useState(null);
  const [selected, setSelected] = useState(null);
  const [mainTab, setMainTab] = useState("exams");

  const setDraft = (key, value) =>
    setDraftFilters((prev) => ({ ...prev, [key]: value }));

  const applyFilters = (e) => {
    e?.preventDefault?.();
    setAppliedFilters(draftFilters);
    setPage(1);
  };

  const resetFilters = () => {
    setDraftFilters({ ...DEFAULT_FILTERS });
    setAppliedFilters({ ...DEFAULT_FILTERS });
    setPage(1);
  };

  const isAnyFilterActive = useMemo(
    () =>
      Object.entries(appliedFilters).some(
        ([k, v]) => v !== DEFAULT_FILTERS[k],
      ) ||
      Object.entries(draftFilters).some(([k, v]) => v !== DEFAULT_FILTERS[k]),
    [appliedFilters, draftFilters],
  );

  const hasUnappliedChanges = useMemo(
    () => JSON.stringify(draftFilters) !== JSON.stringify(appliedFilters),
    [draftFilters, appliedFilters],
  );

  // ── Lookups (loaded once, cached indefinitely) ──────────────────────────────
  const { data: grpRes } = useQuery({
    queryKey: ["groups", branchId],
    queryFn: () => groupsApi.getByBranch(branchId),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const groups = grpRes?.data?.data || [];

  // The level carries the default pass mark a new exam inherits.
  const { data: lvlRes } = useQuery({
    queryKey: ["levels"],
    queryFn: () => lookupsApi.getLevels(),
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const levels = lvlRes?.data?.data || [];

  const queryParams = {
    page,
    pageSize: PAGE_SIZE,
    ...(appliedFilters.groupId && { groupId: appliedFilters.groupId }),
    ...(appliedFilters.typeFilter && {
      isFinalExam: appliedFilters.typeFilter === "final",
    }),
    ...(appliedFilters.monthFilter && {
      month: Number(appliedFilters.monthFilter),
    }),
    ...(appliedFilters.yearFilter && {
      year: Number(appliedFilters.yearFilter),
    }),
    ...(appliedFilters.resultFilter && {
      resultFilter: appliedFilters.resultFilter,
    }),
  };

  // ── Main paged exam list — server-ordered newest-created-first ─────────────
  const {
    data: exmRes,
    isLoading,
    isFetching,
  } = useQuery({
    queryKey: ["exams", branchId, queryParams],
    queryFn: () => examsApi.getByBranch(branchId, queryParams),
    enabled: !!branchId,
    keepPreviousData: true,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const pagedData = exmRes?.data?.data;
  const pagedExams = pagedData?.items || [];
  const totalCount = pagedData?.totalCount ?? 0;
  const totalPages = pagedData?.totalPages ?? 1;

  // ── Lightweight count queries for the stat cards (pageSize:1) ──────────────
  const { data: totalCountRes } = useQuery({
    queryKey: ["exams-count-total", branchId],
    queryFn: () => examsApi.getByBranch(branchId, { page: 1, pageSize: 1 }),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const { data: finalCountRes } = useQuery({
    queryKey: ["exams-count-final", branchId],
    queryFn: () =>
      examsApi.getByBranch(branchId, {
        page: 1,
        pageSize: 1,
        isFinalExam: true,
      }),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });
  const { data: regularCountRes } = useQuery({
    queryKey: ["exams-count-regular", branchId],
    queryFn: () =>
      examsApi.getByBranch(branchId, {
        page: 1,
        pageSize: 1,
        isFinalExam: false,
      }),
    enabled: !!branchId,
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnMount: false,
    refetchOnReconnect: false,
  });

  const totalExamsCount = totalCountRes?.data?.data?.totalCount ?? 0;
  const finalCount = finalCountRes?.data?.data?.totalCount ?? 0;
  const regularCount = regularCountRes?.data?.data?.totalCount ?? 0;

  const invalidate = () => {
    qc.invalidateQueries(["exams"]);
    qc.invalidateQueries(["exams-count-total"]);
    qc.invalidateQueries(["exams-count-final"]);
    qc.invalidateQueries(["exams-count-regular"]);
    qc.invalidateQueries(["exam-options"]);
  };

  const createMut = useMutation({
    mutationFn: (d) => examsApi.create(d),
    onSuccess: () => {
      toast.success("Exam created");
      invalidate();
      setModal(null);
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const updateMut = useMutation({
    mutationFn: (d) => examsApi.update(d),
    onSuccess: () => {
      toast.success("Exam updated");
      invalidate();
      setModal(null);
      setSelected(null);
    },
    onError: (e) => toast.error(e.response?.data?.message || "Error"),
  });

  const editInitial = useMemo(() => {
    if (!selected) return {};
    const dt = new Date(selected.examDate);
    const pad = (n) => String(n).padStart(2, "0");
    const local = `${dt.getFullYear()}-${pad(dt.getMonth() + 1)}-${pad(dt.getDate())}T${pad(dt.getHours())}:${pad(dt.getMinutes())}`;
    return {
      id: selected.id,
      groupId: selected.groupId,
      title: selected.title,
      totalMarks: selected.totalMarks,
      passPercentage: selected.passPercentage,
      examDate: local,
      durationMins: selected.durationMins,
      isFinalExam: selected.isFinalExam,
    };
  }, [selected]);

  return (
    <div className="p-6 pb-16 min-h-screen flex flex-col">
      <PageHeader
        title="Exams"
        subtitle="Manage exams, results, and rankings"
        action={
          <Button icon={Plus} onClick={() => setModal("create")}>
            New Exam
          </Button>
        }
      />

      <div className="grid grid-cols-2 lg:grid-cols-4 gap-4 mb-6">
        <StatCard
          title="Total Exams"
          value={totalExamsCount}
          icon={ClipboardList}
          color="bg-primary-900"
        />
        <StatCard
          title="Final Exams"
          value={finalCount}
          icon={Award}
          color="bg-amber-500"
        />
        <StatCard
          title="Regular Tests"
          value={regularCount}
          icon={ClipboardList}
          color="bg-blue-500"
        />
        <StatCard
          title="Active Groups"
          value={groups.filter((g) => g.groupStatus === "ACTIVE").length}
          icon={ClipboardList}
          color="bg-green-600"
        />
      </div>

      <div className="mb-4">
        <Tabs
          tabs={[
            { key: "exams", label: "Exams", count: totalExamsCount },
            { key: "rankings", label: "Rankings", icon: Trophy },
          ]}
          active={mainTab}
          onChange={setMainTab}
        />
      </div>

      {mainTab === "exams" && (
        <>
          <div className="card mb-4">
            <form
              onSubmit={applyFilters}
              className="p-4 border-b dark:border-gray-700 space-y-3"
            >
              <div className="flex flex-wrap items-end gap-3">
                <div className="flex-1 min-w-48">
                  <label className="label text-xs mb-1 block">Group</label>
                  <select
                    className="input w-full text-sm"
                    value={draftFilters.groupId}
                    onChange={(e) => setDraft("groupId", e.target.value)}
                  >
                    <option value="">— All Groups —</option>
                    {groups.map((g) => (
                      <option key={g.id} value={g.id}>
                        {g.name} ({g.languageName} {g.levelCode})
                      </option>
                    ))}
                  </select>
                </div>
                <button
                  type="button"
                  onClick={resetFilters}
                  title="Reset all filters"
                  disabled={!isAnyFilterActive}
                  className={`flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs font-medium transition-colors self-end ${isAnyFilterActive ? "bg-red-50 text-red-600 hover:bg-red-100 dark:bg-red-900/20 dark:text-red-400 border border-red-200 dark:border-red-800" : "bg-gray-100 text-gray-400 dark:bg-gray-800 dark:text-gray-600 cursor-default"}`}
                >
                  <RotateCcw size={12} /> Reset Filters
                </button>
              </div>
              <div className="flex flex-wrap items-end gap-3">
                <div>
                  <label className="label text-xs mb-1 block">Month</label>
                  <select
                    className="input w-36 text-sm"
                    value={draftFilters.monthFilter}
                    onChange={(e) => setDraft("monthFilter", e.target.value)}
                  >
                    <option value="">All Months</option>
                    {MONTHS.map((m) => (
                      <option key={m.value} value={m.value}>
                        {m.label}
                      </option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="label text-xs mb-1 block">Year</label>
                  <select
                    className="input w-28 text-sm"
                    value={draftFilters.yearFilter}
                    onChange={(e) => setDraft("yearFilter", e.target.value)}
                  >
                    <option value="">All Years</option>
                    {YEAR_OPTIONS.map((y) => (
                      <option key={y} value={String(y)}>
                        {y}
                      </option>
                    ))}
                  </select>
                </div>
                <div>
                  <label className="label text-xs mb-1 block">Type</label>
                  <select
                    className="input w-36 text-sm"
                    value={draftFilters.typeFilter}
                    onChange={(e) => setDraft("typeFilter", e.target.value)}
                  >
                    <option value="">All Types</option>
                    <option value="final">Final Exams</option>
                    <option value="regular">Regular Tests</option>
                  </select>
                </div>
                <div>
                  <label className="label text-xs mb-1 block">Result</label>
                  <select
                    className="input w-36 text-sm"
                    value={draftFilters.resultFilter}
                    onChange={(e) => setDraft("resultFilter", e.target.value)}
                  >
                    <option value="">All Results</option>
                    <option value="passed">All passed</option>
                    <option value="failed">Has a failure</option>
                  </select>
                </div>

                <Button
                  type="submit"
                  icon={Search}
                  variant={hasUnappliedChanges ? "primary" : "secondary"}
                  loading={isFetching && !isLoading}
                  className="self-end"
                >
                  Apply
                </Button>

                <span className="text-xs text-gray-400 pb-1 ml-auto">
                  {totalCount} records
                </span>
              </div>
            </form>
          </div>

          <div className="card">
            <Table
              loading={isLoading}
              data={pagedExams}
              emptyMsg="No exams found for these filters."
              columns={[
                { key: "title", label: "Title" },
                { key: "groupName", label: "Group" },
                {
                  key: "isFinalExam",
                  label: "Type",
                  render: (r) => (
                    <Badge
                      label={r.isFinalExam ? "FINAL" : "REGULAR"}
                      color={
                        r.isFinalExam
                          ? "bg-amber-100 text-amber-800"
                          : "bg-blue-100 text-blue-800"
                      }
                    />
                  ),
                },
                { key: "totalMarks", label: "Total Marks" },
                {
                  key: "passPercentage",
                  label: "Pass %",
                  render: (r) => `${r.passPercentage}%`,
                },
                {
                  key: "examDate",
                  label: "Date",
                  render: (r) =>
                    new Date(r.examDate).toLocaleDateString("en-GB"),
                },
                {
                  key: "durationMins",
                  label: "Duration",
                  render: (r) => `${r.durationMins} min`,
                },
                {
                  key: "actions",
                  label: "",
                  render: (r) => (
                    <div className="flex items-center gap-1">
                      <button
                        title="View details"
                        onClick={() => {
                          setSelected(r);
                          setModal("detail");
                        }}
                        className="p-1.5 hover:bg-gray-100 dark:hover:bg-gray-700 rounded text-gray-500 dark:text-gray-400"
                      >
                        <Eye size={14} />
                      </button>
                      <button
                        title="Edit exam"
                        onClick={() => {
                          setSelected(r);
                          setModal("edit");
                        }}
                        className="p-1.5 hover:bg-gray-100 dark:hover:bg-gray-700 rounded text-gray-500 dark:text-gray-400"
                      >
                        <Pencil size={14} />
                      </button>
                    </div>
                  ),
                },
              ]}
            />
            {totalPages > 1 && (
              <div className="flex items-center justify-between px-4 py-3 border-t dark:border-gray-700">
                <span className="text-xs text-gray-500">
                  Page {page} of {totalPages}
                </span>
                <div className="flex gap-2">
                  <button
                    disabled={page === 1}
                    onClick={() => setPage((p) => p - 1)}
                    className="btn-secondary disabled:opacity-40 text-xs px-3 py-1"
                  >
                    <ChevronLeft size={14} className="inline -mt-0.5 mr-1" />
                    Prev
                  </button>
                  <button
                    disabled={page === totalPages}
                    onClick={() => setPage((p) => p + 1)}
                    className="btn-secondary disabled:opacity-40 text-xs px-3 py-1"
                  >
                    Next
                    <ChevronRight size={14} className="inline -mt-0.5 ml-1" />
                  </button>
                </div>
              </div>
            )}
          </div>
        </>
      )}

      {mainTab === "rankings" && (
        <RankingsSection groups={groups} branchId={branchId} />
      )}

      <Modal
        open={modal === "create"}
        onClose={() => setModal(null)}
        title="Create Exam"
      >
        <ExamForm
          groups={groups}
          levels={levels}
          onSubmit={createMut.mutate}
          loading={createMut.isPending}
          initial={
            draftFilters.groupId ? { groupId: draftFilters.groupId } : {}
          }
        />
      </Modal>

      {modal === "edit" && selected && (
        <Modal
          open
          onClose={() => {
            setModal(null);
            setSelected(null);
          }}
          title="Edit Exam"
          size="sm"
        >
          <ExamForm
            groups={groups}
            levels={levels}
            onSubmit={updateMut.mutate}
            loading={updateMut.isPending}
            initial={editInitial}
          />
        </Modal>
      )}

      {modal === "detail" && selected && (
        <ExamDetail
          exam={selected}
          onClose={() => {
            setModal(null);
            setSelected(null);
          }}
          branchId={branchId}
        />
      )}
    </div>
  );
}
