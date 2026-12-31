import { useParams } from "react-router-dom";
import StudentProfileView from "../components/StudentProfileView";

/** The student profile as a page. The same view opens inside the attendance modal. */
export default function StudentPortfolio() {
  const { id } = useParams();
  return <StudentProfileView studentId={id} />;
}
